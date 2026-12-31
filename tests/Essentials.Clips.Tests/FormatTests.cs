using System.Diagnostics;
using Essentials.Tools.Clips.Engine;

namespace Essentials.Clips.Tests;

/// <summary>Files that other programs and phones make. They are created with the ffmpeg command, and skipped where that is not installed.</summary>
public class FormatTests
{
    private static readonly bool HasCommand = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)
        .Any(folder => File.Exists(Path.Combine(folder, OperatingSystem.IsWindows() ? "ffmpeg.exe" : "ffmpeg")));

    private static string? Make(string name, string arguments)
    {
        if (!HasCommand) return null;
        var path = Path.Combine(Directory.CreateTempSubdirectory("formats").FullName, name);
        using var process = Process.Start(new ProcessStartInfo("ffmpeg",
            $"-v error -f lavfi -i testsrc2=size=640x360:rate=30:duration=3 -f lavfi -i sine=440:duration=3 {arguments} \"{path}\""))!;
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
        return path;
    }

    [Theory]
    [InlineData("av1.mkv", "-c:v libsvtav1 -preset 10 -c:a libopus")]
    [InlineData("h264-bframes.mp4", "-c:v libx264 -bf 3 -g 60 -c:a aac")]
    [InlineData("hevc10.mkv", "-c:v libx265 -pix_fmt yuv420p10le -x265-params log-level=error -c:a libopus")]
    [InlineData("vp9.webm", "-c:v libvpx-vp9 -deadline realtime -cpu-used 8 -c:a libopus")]
    [InlineData("old.avi", "-c:v mpeg4 -c:a libmp3lame")]
    [InlineData("camera.ts", "-c:v mpeg2video -c:a ac3")]
    [InlineData("windows.wmv", "-c:v wmv2 -c:a wmav2")]
    [InlineData("flash.flv", "-c:v flv -ar 44100 -c:a libmp3lame")]
    [InlineData("surround.mkv", "-c:v libx264 -ac 6 -c:a ac3")]
    [InlineData("silent.mov", "-map 0:v -c:v libx264")]
    public void Plays_seeks_and_exports(string name, string arguments)
    {
        if (Make(name, arguments) is not { } path) return;
        var output = new ClockedOutput();
        using (var player = new Player(path, output))
        {
            Assert.InRange(player.Duration, 2.8, 3.3);
            using (var first = MediaTests.WaitPicture(player)) Assert.InRange(first!.Time, 0, 0.12);
            player.Seek(1.5);
            using (var picture = MediaTests.WaitPicture(player)) Assert.InRange(picture!.Time, 1.47, 1.56);
            player.Play();
            var watch = Stopwatch.StartNew();
            while (!player.HasEnded && watch.Elapsed.TotalSeconds < 4) { player.TakePicture()?.Dispose(); Thread.Sleep(3); }
            Assert.True(player.HasEnded);
            Assert.InRange(watch.Elapsed.TotalSeconds, 1.2, 2.3);
            Assert.Null(player.Error);
        }
        var exact = Path.ChangeExtension(path, ".exact.mp4");
        Exporter.Run(new ExportOptions { Source = path, Target = exact, Start = 0.5, End = 2, Kind = ExportKind.Encode }, null, default);
        var stats = MediaTests.Measure(exact);
        Assert.InRange(stats.Pictures, 44, 46);
        if (name != "silent.mov") Assert.InRange(stats.SoundSeconds, 1.47, 1.58);

        var copy = Path.ChangeExtension(path, ".copy.mkv");
        Exporter.Run(new ExportOptions { Source = path, Target = copy, Start = 1, End = 2.5 }, null, default);
        Assert.InRange(MediaTests.Measure(copy).LastPicture, 1.3, 2.6);
        Directory.Delete(Path.GetDirectoryName(path)!, true);
    }

    [Fact]
    public void Phone_video_is_turned_upright()
    {
        if (Make("flat.mp4", "-c:v libx264 -c:a aac") is not { } flat) return;
        var path = Path.Combine(Path.GetDirectoryName(flat)!, "phone.mp4");
        Process.Start("ffmpeg", $"-v error -display_rotation 270 -i \"{flat}\" -c copy \"{path}\"").WaitForExit();
        using (var reader = new MediaReader(path)) Assert.Equal(90, reader.Details.Rotation);
        var still = StillPicture.Grab(path, 1, 0, 0)!;
        Assert.Equal((360, 640), (still.Width, still.Height));
        var target = Path.ChangeExtension(path, ".out.mp4");
        Exporter.Run(new ExportOptions { Source = path, Target = target, Start = 0, End = 1, Kind = ExportKind.Encode }, null, default);
        using var made = new MediaReader(target);
        Assert.Equal((360, 640, 0), (made.Details.Width, made.Details.Height, made.Details.Rotation));
        Directory.Delete(Path.GetDirectoryName(path)!, true);
    }

    [Fact]
    public void Subtitles_inside_and_beside_the_file_show()
    {
        if (Make("film.mkv", "-c:v libx264 -c:a aac") is not { } film) return;
        var folder = Path.GetDirectoryName(film)!;
        var text = "1\n00:00:01,000 --> 00:00:02,000\nHello there\n";
        File.WriteAllText(Path.Combine(folder, "in.srt"), text);
        var inside = Path.Combine(folder, "inside.mkv");
        Process.Start("ffmpeg", $"-v error -i \"{film}\" -i \"{folder}/in.srt\" -c copy -c:s srt \"{inside}\"").WaitForExit();
        using (var player = new Player(inside, new ClockedOutput()))
        {
            var track = Assert.Single(player.Details.Subtitles);
            MediaTests.WaitPicture(player)?.Dispose();
            player.SelectSubtitles(track.Stream);
            player.Play();
            var watch = Stopwatch.StartNew();
            while (player.Position < 1.2 && watch.Elapsed.TotalSeconds < 4) { player.TakePicture()?.Dispose(); Thread.Sleep(5); }
            Assert.Equal("Hello there", player.SubtitleAt(1.5));
            Assert.Null(player.SubtitleAt(2.5));
        }
        File.WriteAllText(Path.Combine(folder, "film.en.srt"), text);
        using (var player = new Player(film, new ClockedOutput())) Assert.Equal("Hello there", player.SubtitleAt(1.5));
        Directory.Delete(folder, true);
    }

    [Fact]
    public void Sound_only_files_play_to_the_end()
    {
        if (Make("song.mp3", "-map 1:a -t 1.5") is not { } path) return;
        using var player = new Player(path, new ClockedOutput());
        Assert.False(player.Details.HasVideo);
        player.Play();
        var watch = Stopwatch.StartNew();
        while (!player.HasEnded && watch.Elapsed.TotalSeconds < 4) Thread.Sleep(5);
        Assert.InRange(watch.Elapsed.TotalSeconds, 1.3, 2.2);
        Directory.Delete(Path.GetDirectoryName(path)!, true);
    }
}
