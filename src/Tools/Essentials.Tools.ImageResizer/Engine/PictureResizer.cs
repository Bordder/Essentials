using ImageMagick;

namespace Essentials.ImageResizer;

public enum ResizeStatus { Done, Skipped, Failed }

/// <param name="Message">In words for the person. Empty when everything went as asked.</param>
public sealed record ResizeResult(string Source, ResizeStatus Status, string? Output = null, string Message = "",
    int Width = 0, int Height = 0, long BytesBefore = 0, long BytesAfter = 0);

/// <summary>
/// Resizes pictures. New files are written under a temporary name and renamed when complete, so
/// stopping or crashing never leaves half a picture under a real name.
/// </summary>
/// <param name="recycle">Sends a file to the Recycle Bin, and throws when it can't.</param>
public sealed class PictureResizer(Action<string> recycle)
{
    private const string Damaged = "This picture is damaged or not a kind that can be read.";

    static PictureResizer()
    {
        // Long animations need every frame at once. Past this, the frames go to a temporary file instead of filling the memory.
        var quarter = (ulong)GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 4;
        ResourceLimits.Memory = quarter;
        ResourceLimits.MaxMemoryRequest = quarter;
    }

    /// <summary>Resizes several pictures at once. Results come back in the order of the paths.</summary>
    /// <param name="finished">Called from a background thread after each picture.</param>
    public async Task<IReadOnlyList<ResizeResult>> ResizeAllAsync(IReadOnlyList<string> paths, SizePreset preset, ResizeOptions options,
        Action<ResizeResult>? finished = null, CancellationToken cancel = default)
    {
        var results = new ResizeResult[paths.Count];
        // Half the processor at most, so a game or video in front stays smooth.
        var parallel = new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 2, 1, 4) };
        await Parallel.ForAsync(0, paths.Count, parallel, (index, _) =>
        {
            results[index] = Resize(paths[index], preset, options, cancel);
            finished?.Invoke(results[index]);
            return ValueTask.CompletedTask;
        });
        return results;
    }

    /// <summary>Resizes one picture. Problems with the file come back as a result, not as an exception.</summary>
    public ResizeResult Resize(string path, SizePreset preset, ResizeOptions options, CancellationToken cancel = default)
    {
        try
        {
            cancel.ThrowIfCancellationRequested();
            return ResizeCore(path, preset, options, cancel);
        }
        catch (OperationCanceledException) { return new(path, ResizeStatus.Skipped, Message: "Stopped before this one."); }
        catch (MagickException) { return Failed(Damaged); }
        catch (FileNotFoundException) { return Failed("The file is no longer there."); }
        catch (DirectoryNotFoundException) { return Failed("The folder is no longer there."); }
        catch (UnauthorizedAccessException) { return Failed("Windows doesn't allow changes here. Try saving to another folder."); }
        catch (IOException error) { return Failed(error.Message); }

        ResizeResult Failed(string message) => new(path, ResizeStatus.Failed, Message: message);
    }

    private ResizeResult ResizeCore(string path, SizePreset preset, ResizeOptions options, CancellationToken cancel)
    {
        path = Path.GetFullPath(path);
        using var pages = new MagickImageCollection();
        PictureKind kind;
        long bytesBefore;
        using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            bytesBefore = file.Length;
            var start = new byte[4096];
            var count = file.ReadAtLeast(start, start.Length, throwOnEndOfStream: false);
            if (PictureFiles.Detect(start.AsSpan(0, count)) is not { } detected)
                return new(path, ResizeStatus.Failed, Message: Damaged);
            kind = detected;
            if (kind == PictureKind.Png && start.AsSpan(0, count).IndexOf("acTL"u8) >= 0)
                return new(path, ResizeStatus.Skipped, Message: "Left alone, because resizing an animated PNG would lose its movement.");

            var cutShort = false;
            pages.Warning += (_, e) => cutShort |= e.Message.Contains("premature end", StringComparison.OrdinalIgnoreCase);
            file.Position = 0;
            pages.Read(file, new MagickReadSettings { Format = ReadFormat(kind) });
            if (cutShort || pages.Count == 0) return new(path, ResizeStatus.Failed, Message: Damaged);
        }
        cancel.ThrowIfCancellationRequested();

        var animated = pages.Count > 1 && kind is PictureKind.Gif or PictureKind.WebP;
        // Later pictures inside HEIC and AVIF files are thumbnails and depth maps.
        if (kind is PictureKind.Heic or PictureKind.Avif) KeepFirst(pages);
        if (animated) pages.Coalesce();

        var target = TargetKind(kind, options.Format, pages[0].HasAlpha);
        var message = kind == PictureKind.Heic && options.Format == OutputFormat.Same
            ? $"Saved as {(target == PictureKind.Jpeg ? "JPEG" : "PNG")}, because HEIC files can't be written."
            : "";
        if (pages.Count > 1 && !CanHoldMany(target, animated))
        {
            KeepFirst(pages);
            message = animated ? "Only the first frame was kept, because this format can't move." : "Only the first page was kept, because this format holds one picture.";
            animated = false;
        }

        var changed = target != kind || options.RemoveDetails;
        foreach (var page in pages)
        {
            cancel.ThrowIfCancellationRequested();
            page.AutoOrient();
            var plan = SizeMath.Plan((int)page.Width, (int)page.Height, preset, options.OnlyShrink, options.TurnForPortrait);
            if (plan.Scales((int)page.Width, (int)page.Height))
            {
                page.Resize(new MagickGeometry((uint)plan.Width, (uint)plan.Height) { IgnoreAspectRatio = true });
                changed = true;
            }
            if (plan.Crops)
            {
                page.Crop((uint)plan.CropWidth, (uint)plan.CropHeight, Gravity.Center);
                page.ResetPage();
                changed = true;
            }
            Prepare(page, target, options);
        }

        var (width, height) = ((int)pages[0].Width, (int)pages[0].Height);
        if (!changed && options.Save != SaveMode.Folder)
            return new(path, ResizeStatus.Skipped, Message: "Already that size or smaller.", Width: width, Height: height, BytesBefore: bytesBefore);

        var folder = options.Save == SaveMode.Folder ? Path.GetFullPath(options.Folder) : Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(folder);
        var temporary = Path.Combine(folder, $".essentials-{Guid.NewGuid():N}.tmp");
        try
        {
            if (changed) Write(pages, temporary, target, animated);
            else File.Copy(path, temporary);
            if (options.KeepDate) File.SetLastWriteTimeUtc(temporary, File.GetLastWriteTimeUtc(path));
            var bytesAfter = new FileInfo(temporary).Length;
            cancel.ThrowIfCancellationRequested();

            var ownExtension = Path.GetExtension(path);
            var extension = PictureFiles.ExtensionFits(ownExtension, target) ? ownExtension : PictureFiles.Extension(target);
            var name = Path.GetFileNameWithoutExtension(path);
            string output;
            if (options.Save == SaveMode.Replace)
            {
                output = Replace(path, temporary, Path.Combine(folder, name + extension), out var note);
                message = $"{message} {note}".Trim();
            }
            else
            {
                var newName = FileNames.Build(options.NamePattern, name, preset.Name, width, height);
                output = FileNames.MoveToFree(temporary, Path.Combine(folder, newName + extension));
            }
            return new(path, ResizeStatus.Done, output, message, width, height, bytesBefore, bytesAfter);
        }
        finally { File.Delete(temporary); }
    }

    /// <summary>
    /// Swaps the new picture in. The original is first set aside under a clear name and only then
    /// goes to the bin, so at every moment at least one whole picture exists.
    /// </summary>
    private string Replace(string original, string temporary, string wanted, out string note)
    {
        var created = File.GetCreationTimeUtc(original);
        var aside = FileNames.MoveToFree(original, Path.Combine(Path.GetDirectoryName(original)!,
            $"{Path.GetFileNameWithoutExtension(original)} (original){Path.GetExtension(original)}"));
        string output;
        try { output = FileNames.MoveToFree(temporary, wanted); }
        catch
        {
            File.Move(aside, original);
            throw;
        }

        note = "";
        try { File.SetCreationTimeUtc(output, created); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { /* Only a date. */ }
        try { recycle(aside); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            note = $"The original could not go to the Recycle Bin, so it is still here as {Path.GetFileName(aside)}.";
        }
        return output;
    }

    private static void Prepare(IMagickImage<ushort> page, PictureKind target, ResizeOptions options)
    {
        if (target is PictureKind.Jpeg or PictureKind.WebP or PictureKind.Avif) page.Quality = (uint)Math.Clamp(options.Quality, 1, 100);
        if (target == PictureKind.Jpeg && page.HasAlpha)
        {
            page.BackgroundColor = MagickColors.White;
            page.Alpha(AlphaAction.Remove);
        }
        if (page.ColorSpace == ColorSpace.CMYK && target is not (PictureKind.Jpeg or PictureKind.Tiff))
        {
            if (!page.TransformColorSpace(ColorProfiles.USWebCoatedSWOP, ColorProfiles.SRGB)) page.ColorSpace = ColorSpace.sRGB;
        }

        if (options.RemoveDetails)
        {
            var colours = page.GetColorProfile();
            page.Strip();
            if (colours is not null) page.SetProfile(colours);
        }
        else if (page.GetExifProfile() is { } exif)
        {
            // These describe the old picture. Some viewers show the old thumbnail or turn the picture twice.
            exif.RemoveThumbnail();
            if (exif.GetValue(ExifTag.Orientation) is not null) exif.SetValue(ExifTag.Orientation, (ushort)1);
            if (exif.GetValue(ExifTag.PixelXDimension) is not null) exif.SetValue(ExifTag.PixelXDimension, new Number(page.Width));
            if (exif.GetValue(ExifTag.PixelYDimension) is not null) exif.SetValue(ExifTag.PixelYDimension, new Number(page.Height));
            page.SetProfile(exif);
        }
    }

    private static void Write(MagickImageCollection pages, string path, PictureKind target, bool animated)
    {
        if (animated && target == PictureKind.Gif) pages.OptimizePlus();
        // TIFF reads back what it wrote to link its pages.
        using var file = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite);
        if (pages.Count == 1) pages[0].Write(file, WriteFormat(target));
        else pages.Write(file, WriteFormat(target));
    }

    private static void KeepFirst(MagickImageCollection pages)
    {
        while (pages.Count > 1)
        {
            var last = pages[^1];
            pages.RemoveAt(pages.Count - 1);
            last.Dispose();
        }
    }

    private static bool CanHoldMany(PictureKind target, bool animated) =>
        animated ? target is PictureKind.Gif or PictureKind.WebP : target is PictureKind.Tiff;

    private static PictureKind TargetKind(PictureKind source, OutputFormat wanted, bool seeThrough) => wanted switch
    {
        OutputFormat.Jpeg => PictureKind.Jpeg,
        OutputFormat.Png => PictureKind.Png,
        OutputFormat.WebP => PictureKind.WebP,
        _ => source == PictureKind.Heic ? seeThrough ? PictureKind.Png : PictureKind.Jpeg : source,
    };

    private static MagickFormat ReadFormat(PictureKind kind) => kind == PictureKind.Heic ? MagickFormat.Heic : WriteFormat(kind);

    private static MagickFormat WriteFormat(PictureKind kind) => kind switch
    {
        PictureKind.Jpeg => MagickFormat.Jpeg,
        PictureKind.Png => MagickFormat.Png,
        PictureKind.Gif => MagickFormat.Gif,
        PictureKind.Bmp => MagickFormat.Bmp,
        PictureKind.Tiff => MagickFormat.Tiff,
        PictureKind.WebP => MagickFormat.WebP,
        PictureKind.Avif => MagickFormat.Avif,
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };
}
