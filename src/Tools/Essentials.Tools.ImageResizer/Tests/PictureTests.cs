using System.Diagnostics;
using ImageMagick;

namespace Essentials.ImageResizer.Tests;

public sealed class PictureTests : IDisposable
{
    private static readonly SizePreset Small = new("Small", 100, 100);
    private readonly string _folder = Directory.CreateTempSubdirectory("resizer").FullName;
    private readonly List<string> _recycled = [];
    private readonly PictureResizer _resizer;

    public PictureTests() => _resizer = new PictureResizer(path => { _recycled.Add(Path.GetFileName(path)); File.Delete(path); });

    public void Dispose() => Directory.Delete(_folder, true);

    private string At(string name) => Path.Combine(_folder, name);
    private string[] Files => [.. Directory.EnumerateFiles(_folder, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(_folder, f)).Order(StringComparer.Ordinal)];

    private string Make(string name, uint w = 400, uint h = 200, Action<MagickImage>? edit = null)
    {
        using var image = new MagickImage(MagickColors.SteelBlue, w, h);
        edit?.Invoke(image);
        image.Write(At(name));
        return At(name);
    }

    private ResizeResult Run(string path, SizePreset? preset = null, ResizeOptions? options = null)
    {
        var result = _resizer.Resize(path, preset ?? Small, options ?? new());
        Assert.True(result.Status == ResizeStatus.Done, result.Message);
        return result;
    }

    [Theory]
    [InlineData("a.jpg", MagickFormat.Jpeg)]
    [InlineData("a.png", MagickFormat.Png)]
    [InlineData("a.bmp", MagickFormat.Bmp)]
    [InlineData("a.gif", MagickFormat.Gif)]
    [InlineData("a.tif", MagickFormat.Tiff)]
    [InlineData("a.webp", MagickFormat.WebP)]
    [InlineData("a.avif", MagickFormat.Avif)]
    public void Writes_a_copy_in_the_same_format(string name, MagickFormat format)
    {
        var before = File.ReadAllBytes(Make(name));
        var result = Run(At(name));
        var info = new MagickImageInfo(result.Output!);
        Assert.Equal((100u, 50u), (info.Width, info.Height));
        Assert.Equal(PictureFiles.Detect(File.ReadAllBytes(At(name))), PictureFiles.Detect(File.ReadAllBytes(result.Output!)));
        Assert.Equal(At($"a (Small){Path.GetExtension(name)}"), result.Output);
        Assert.Equal(before, File.ReadAllBytes(At(name)));
        Assert.Equal((100, 50), (result.Width, result.Height));
        _ = format;
    }

    [Fact]
    public void Heic_photos_become_jpeg()
    {
        Make("in.png");
        using (var tool = Process.Start("heif-enc", ["-o", At("a.heic"), At("in.png")])) tool.WaitForExit();
        var result = Run(At("a.heic"));
        Assert.Equal(At("a (Small).jpg"), result.Output);
        Assert.Equal(PictureKind.Jpeg, PictureFiles.Detect(File.ReadAllBytes(result.Output!)));
        Assert.Contains("JPEG", result.Message);
    }

    [Fact]
    public void Existing_files_are_never_overwritten()
    {
        Make("a.png");
        File.WriteAllText(At("a (Small).png"), "mine");
        Assert.Equal(At("a (Small) (2).png"), Run(At("a.png")).Output);
        Assert.Equal("mine", File.ReadAllText(At("a (Small).png")));
    }

    [Fact]
    public void Turned_photos_stay_upright()
    {
        Make("a.jpg", 400, 200, i => { i.Orientation = ImageMagick.Orientation.RightTop; Exif(i, e => e.SetValue(ExifTag.Orientation, (ushort)6)); });
        using var output = new MagickImage(Run(At("a.jpg")).Output!);
        Assert.Equal((50u, 100u), (output.Width, output.Height));
        Assert.True(output.Orientation is ImageMagick.Orientation.TopLeft or ImageMagick.Orientation.Undefined);
        Assert.Equal((ushort)1, output.GetExifProfile()!.GetValue(ExifTag.Orientation)?.Value ?? 1);
    }

    private static void Exif(MagickImage image, Action<ExifProfile> edit)
    {
        var exif = new ExifProfile();
        edit(exif);
        image.SetProfile(exif);
    }

    private static void Details(MagickImage image)
    {
        Exif(image, e => { e.SetValue(ExifTag.Model, "Phone"); e.SetValue(ExifTag.PixelXDimension, new Number(400u)); e.SetValue(ExifTag.PixelYDimension, new Number(200u)); });
        image.SetProfile(ColorProfiles.AdobeRGB1998);
        image.Comment = "secret";
    }

    [Fact]
    public void Details_and_colours_are_kept_and_sizes_corrected()
    {
        Make("a.jpg", edit: Details);
        using var output = new MagickImage(Run(At("a.jpg")).Output!);
        Assert.Equal("Phone", output.GetExifProfile()!.GetValue(ExifTag.Model)!.Value);
        Assert.Equal(100u, (uint)output.GetExifProfile()!.GetValue(ExifTag.PixelXDimension)!.Value);
        Assert.NotNull(output.GetColorProfile());
    }

    [Fact]
    public void Removing_details_keeps_only_the_colours()
    {
        Make("a.jpg", edit: Details);
        using var output = new MagickImage(Run(At("a.jpg"), options: new() { RemoveDetails = true }).Output!);
        Assert.Null(output.GetExifProfile());
        Assert.Null(output.Comment);
        Assert.NotNull(output.GetColorProfile());
    }

    [Theory]
    [InlineData("a.gif")]
    [InlineData("a.webp")]
    public void Animations_keep_every_frame(string name)
    {
        using (var frames = new MagickImageCollection())
        {
            foreach (var colour in new[] { MagickColors.Red, MagickColors.Green, MagickColors.Blue })
                frames.Add(new MagickImage(colour, 400, 200) { AnimationDelay = 20 });
            frames.Write(At(name));
        }
        using var output = new MagickImageCollection(Run(At(name)).Output!);
        Assert.Equal(3, output.Count);
        output.Coalesce();
        Assert.All(output, frame => Assert.Equal((100u, 50u, 0.2), (frame.Width, frame.Height, frame.AnimationDelay / (double)frame.AnimationTicksPerSecond)));
        Assert.True(output[2].GetPixels().GetPixel(50, 25).ToColor()!.B > output[2].GetPixels().GetPixel(50, 25).ToColor()!.R);
    }

    [Fact]
    public void Animated_png_is_refused_instead_of_losing_frames()
    {
        var bytes = File.ReadAllBytes(Make("a.png")).ToList();
        bytes.InsertRange(33, [0, 0, 0, 8, .. "acTL"u8, 0, 0, 0, 2, 0, 0, 0, 0, 0xF3, 0x8D, 0x93, 0x70]);
        File.WriteAllBytes(At("a.png"), [.. bytes]);
        var result = _resizer.Resize(At("a.png"), Small, new());
        Assert.Equal(ResizeStatus.Skipped, result.Status);
        Assert.Contains("animated", result.Message);
    }

    [Fact]
    public void Every_page_of_a_tiff_is_resized()
    {
        using (var pages = new MagickImageCollection { new MagickImage(MagickColors.Red, 400, 200), new MagickImage(MagickColors.Blue, 200, 400) })
            pages.Write(At("a.tif"));
        using var output = new MagickImageCollection(Run(At("a.tif")).Output!);
        Assert.Equal([(100u, 50u), (50u, 100u)], output.Select(p => (p.Width, p.Height)));
    }

    [Fact]
    public void See_through_pictures_get_a_white_background_as_jpeg()
    {
        using (var image = new MagickImage(MagickColors.Transparent, 400, 200)) image.Write(At("a.png"));
        using var output = new MagickImage(Run(At("a.png"), options: new() { Format = OutputFormat.Jpeg }).Output!);
        Assert.Equal(MagickFormat.Jpeg, output.Format);
        Assert.True(output.GetPixels().GetPixel(5, 5).ToColor()!.R > 65000);
    }

    [Fact]
    public void See_through_parts_survive_in_png()
    {
        using (var image = new MagickImage(MagickColors.Transparent, 400, 200)) image.Write(At("a.png"));
        using var output = new MagickImage(Run(At("a.png")).Output!);
        Assert.Equal(0, output.GetPixels().GetPixel(5, 5).ToColor()!.A);
    }

    [Fact]
    public void Fill_cuts_to_the_exact_box()
    {
        Make("a.png");
        var info = new MagickImageInfo(Run(At("a.png"), new("Square", 100, 100, SizeUnit.Pixels, FitMode.Fill)).Output!);
        Assert.Equal((100u, 100u), (info.Width, info.Height));
    }

    [Fact]
    public void Replacing_puts_the_original_in_the_bin_under_a_clear_name()
    {
        Make("a.png");
        var result = Run(At("a.png"), options: new() { Save = SaveMode.Replace });
        Assert.Equal(At("a.png"), result.Output);
        Assert.Equal(100u, new MagickImageInfo(At("a.png")).Width);
        Assert.Equal(["a (original).png"], _recycled);
        Assert.Equal(["a.png"], Files);
    }

    [Fact]
    public void Replacing_keeps_the_original_beside_it_when_the_bin_fails()
    {
        Make("a.png");
        var result = new PictureResizer(_ => throw new IOException("no bin")).Resize(At("a.png"), Small, new() { Save = SaveMode.Replace });
        Assert.Equal(ResizeStatus.Done, result.Status);
        Assert.Equal(["a (original).png", "a.png"], Files);
        Assert.Contains("a (original).png", result.Message);
    }

    [Fact]
    public void Replacing_with_another_format_changes_the_ending()
    {
        Make("a.png");
        var result = Run(At("a.png"), options: new() { Save = SaveMode.Replace, Format = OutputFormat.Jpeg });
        Assert.Equal(At("a.jpg"), result.Output);
        Assert.Equal(["a.jpg"], Files);
    }

    [Fact]
    public void Small_enough_pictures_are_skipped()
    {
        Make("a.png", 50, 50);
        var result = _resizer.Resize(At("a.png"), Small, new());
        Assert.Equal(ResizeStatus.Skipped, result.Status);
        Assert.Equal(["a.png"], Files);
    }

    [Fact]
    public void A_chosen_folder_gets_small_pictures_unchanged()
    {
        var bytes = File.ReadAllBytes(Make("a.png", 50, 50));
        var result = Run(At("a.png"), options: new() { Save = SaveMode.Folder, Folder = At("out"), NamePattern = "{name}" });
        Assert.Equal(At(Path.Combine("out", "a.png")), result.Output);
        Assert.Equal(bytes, File.ReadAllBytes(result.Output!));
    }

    [Fact]
    public void Small_pictures_are_still_converted()
    {
        Make("a.png", 50, 50);
        Assert.Equal(50u, new MagickImageInfo(Run(At("a.png"), options: new() { Format = OutputFormat.WebP }).Output!).Width);
    }

    [Fact]
    public void Broken_files_fail_cleanly_and_stay_untouched()
    {
        var good = File.ReadAllBytes(Make("a.png", 400, 200, i => i.AddNoise(NoiseType.Random)));
        File.WriteAllBytes(At("a.png"), good[..(good.Length / 2)]);
        var result = _resizer.Resize(At("a.png"), Small, new() { Save = SaveMode.Replace });
        Assert.Equal(ResizeStatus.Failed, result.Status);
        Assert.Equal(good.Length / 2, new FileInfo(At("a.png")).Length);
        Assert.Equal(["a.png"], Files);
    }

    [Fact]
    public void Contents_decide_the_type_so_a_disguised_file_is_refused()
    {
        File.WriteAllText(At("a.jpg"), "<svg xmlns='http://www.w3.org/2000/svg'><image href='/etc/passwd'/></svg>");
        Assert.Equal(ResizeStatus.Failed, _resizer.Resize(At("a.jpg"), Small, new()).Status);
    }

    [Fact]
    public void A_png_named_jpg_is_saved_as_a_real_jpg_name_match()
    {
        Make("a.png");
        File.Move(At("a.png"), At("a.jpg"));
        var result = Run(At("a.jpg"));
        Assert.Equal(At("a (Small).png"), result.Output);
    }

    [Fact]
    public void Odd_names_are_read_literally()
    {
        Make("a.png");
        File.Move(At("a.png"), At("holiday [0-1] 100% %d.png"));
        Assert.Equal(At("holiday [0-1] 100% %d (Small).png"), Run(At("holiday [0-1] 100% %d.png")).Output);
    }

    [Fact]
    public void The_date_can_be_kept()
    {
        Make("a.png");
        var date = new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(At("a.png"), date);
        Assert.Equal(date, File.GetLastWriteTimeUtc(Run(At("a.png"), options: new() { KeepDate = true }).Output!));
    }

    [Fact]
    public async Task Same_named_results_from_many_files_all_survive()
    {
        var paths = Enumerable.Range(0, 12).Select(i =>
        {
            Directory.CreateDirectory(At($"d{i}"));
            return Make(Path.Combine($"d{i}", "a.png"));
        }).ToArray();
        var seen = 0;
        var results = await _resizer.ResizeAllAsync(paths, Small, new() { Save = SaveMode.Folder, Folder = At("out") }, _ => Interlocked.Increment(ref seen));
        Assert.All(results, r => Assert.Equal(ResizeStatus.Done, r.Status));
        Assert.Equal(paths, results.Select(r => r.Source));
        Assert.Equal(12, Directory.GetFiles(At("out")).Length);
        Assert.Equal(12, seen);
    }

    [Fact]
    public async Task Stopping_leaves_no_half_files()
    {
        var paths = Enumerable.Range(0, 20).Select(i => Make($"{i}.png")).ToArray();
        using var stop = new CancellationTokenSource();
        var results = await _resizer.ResizeAllAsync(paths, Small, new(), _ => stop.Cancel(), stop.Token);
        Assert.Contains(results, r => r.Status == ResizeStatus.Skipped);
        Assert.Equal(20 + results.Count(r => r.Status == ResizeStatus.Done), Files.Length);
    }

    [Fact]
    public void Folders_open_up_and_repeats_and_other_files_drop_out()
    {
        Make("a.png");
        File.WriteAllText(At("notes.txt"), "x");
        Assert.Equal([At("a.png")], PictureFiles.Expand([_folder, At("a.png"), At("notes.txt")]));
    }
}
