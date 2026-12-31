using System.Text.Json;
using ImageMagick;

namespace Essentials.ImageResizer.Tests;

public sealed class ModelTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("resizer").FullName;
    private readonly ResizerSettings _settings = new();
    private int _saves;

    public void Dispose() => Directory.Delete(_folder, true);

    private ResizerModel Model() => new(_settings, () => _saves++, new PictureResizer(File.Delete));

    private string Make(string name, uint w = 4000, uint h = 2000)
    {
        using var image = new MagickImage(MagickColors.SteelBlue, w, h);
        image.Write(Path.Combine(_folder, name));
        return Path.Combine(_folder, name);
    }

    [Fact]
    public async Task Shows_what_each_picture_will_become()
    {
        var model = Model();
        await model.AddAsync([Make("a.png")]);
        model.Selected = model.Sizes.First(s => s.Preset == new SizePreset("Medium", 1920, 1080));
        Assert.Equal("4000 × 2000 to 1920 × 960", model.Files[0].Detail);
        model.Selected = model.Sizes.First(s => s.Preset.Unit == SizeUnit.Percent);
        Assert.Equal("4000 × 2000 to 2000 × 1000", model.Files[0].Detail);
    }

    [Fact]
    public async Task The_button_counts_pictures()
    {
        var model = Model();
        Assert.False(model.CanStart);
        await model.AddAsync([Make("a.png")]);
        Assert.Equal("Resize 1 picture", model.StartText);
        await model.AddAsync([Make("b.png"), Path.Combine(_folder, "a.png")]);
        Assert.Equal("Resize 2 pictures", model.StartText);
        Assert.True(model.CanStart);
    }

    [Fact]
    public async Task Says_when_nothing_added_is_a_picture()
    {
        var model = Model();
        await model.AddAsync([Path.Combine(_folder, "notes.txt")]);
        Assert.Equal("None of those are pictures this tool can read.", model.Summary);
    }

    [Fact]
    public async Task Bad_choices_stop_the_button_and_say_why()
    {
        var model = Model();
        await model.AddAsync([Make("a.png")]);
        model.Selected = model.Custom;
        model.CustomWidth = "";
        model.CustomHeight = "";
        Assert.False(model.CanStart);
        Assert.NotNull(model.Problem);
        model.CustomWidth = "abc";
        Assert.Equal("Sizes are whole numbers.", model.Problem);
        model.CustomWidth = "500";
        Assert.True(model.CanStart);
        model.NamePattern = "x";
        Assert.False(model.CanStart);
        model.Save = SaveMode.Replace; // no name needed
        Assert.True(model.CanStart);
        model.NamePattern = FileNames.DefaultPattern;
        model.Save = SaveMode.Folder;
        Assert.Equal("Choose a folder to save in.", model.Problem);
    }

    [Fact]
    public async Task A_run_reports_every_file_and_the_total()
    {
        var model = Model();
        File.WriteAllText(Path.Combine(_folder, "bad.jpg"), "nope");
        await model.AddAsync([Make("a.png"), Make("b.png"), Make("tiny.png", 10, 10), Path.Combine(_folder, "bad.jpg")]);
        await model.StartAsync();
        Assert.False(model.IsRunning);
        Assert.StartsWith("2 resized, 1 left alone, 1 failed.", model.Summary);
        Assert.True(model.Files[3].IsProblem);
        Assert.Equal(100, model.Progress);
        Assert.Equal(Path.Combine(_folder, "a (Small).png"), model.FirstOutput);
        Assert.False(model.AllWell);
    }

    [Fact]
    public async Task A_finished_picture_can_be_resized_again_at_another_size()
    {
        var model = Model();
        await model.AddAsync([Make("a.png")]);
        await model.StartAsync();
        Assert.True(model.AllWell);
        model.Selected = model.Sizes[1];
        Assert.Contains(" to ", model.Files[0].Detail);
        await model.StartAsync();
        Assert.True(File.Exists(Path.Combine(_folder, "a (Medium).png")));
    }

    [Fact]
    public async Task Replaced_pictures_are_tracked_under_their_new_name()
    {
        var model = Model();
        await model.AddAsync([Make("a.png")]);
        model.Save = SaveMode.Replace;
        model.Format = OutputFormat.Jpeg;
        await model.StartAsync();
        Assert.Equal(Path.Combine(_folder, "a.jpg"), model.Files[0].Path);
        Assert.EndsWith("The original is in the Recycle Bin.", model.Summary);
        model.Selected = model.Sizes.First(s => s.Preset.Unit == SizeUnit.Percent);
        Assert.Equal("1280 × 640 to 640 × 320", model.Files[0].Detail);
    }

    [Fact]
    public void Choices_are_remembered()
    {
        var model = Model();
        model.Selected = model.Sizes[2];
        model.Quality = 70;
        model.RemoveDetails = true;
        Assert.True(_saves >= 3);
        var copy = JsonSerializer.Deserialize<ResizerSettings>(JsonSerializer.Serialize(_settings))!;
        var again = new ResizerModel(copy, () => { }, new PictureResizer(File.Delete));
        Assert.Equal(model.Selected.Preset, again.Selected.Preset);
        Assert.Equal(70, again.Quality);
        Assert.True(again.RemoveDetails);
        Assert.Equal(model.Sizes.Count, again.Sizes.Count);
    }

    [Fact]
    public void A_custom_size_can_be_kept_and_removed()
    {
        var model = Model();
        model.Selected = model.Custom;
        (model.CustomWidth, model.CustomHeight) = ("1080", "1350");
        model.CustomFit = FitMode.Fill;
        model.KeepCustom("Instagram");
        Assert.Equal(new SizePreset("Instagram", 1080, 1350, SizeUnit.Pixels, FitMode.Fill), model.Selected.Preset);
        Assert.Contains(model.Selected.Preset, _settings.Sizes);
        Assert.Same(model.Custom, model.Sizes[^1]);
        model.Remove(model.Selected);
        Assert.DoesNotContain(_settings.Sizes, s => s.Name == "Instagram");
        Assert.Contains(model.Selected, model.Sizes);
    }

    [Fact]
    public void Keeping_a_name_again_updates_that_size()
    {
        var model = Model();
        var count = model.Sizes.Count;
        model.Selected = model.Custom;
        model.CustomWidth = "1000";
        model.KeepCustom("small");
        Assert.Equal(count, model.Sizes.Count);
        Assert.Equal(1000, model.Selected.Preset.Width);
    }

    [Fact]
    public void A_nameless_size_is_named_after_its_numbers()
    {
        var model = Model();
        model.Selected = model.Custom;
        (model.CustomWidth, model.CustomHeight) = ("300", "");
        model.KeepCustom("  ");
        Assert.Equal("300 wide", model.Selected.Preset.Name);
    }

    [Fact]
    public void Damaged_settings_fall_back_to_something_usable()
    {
        _settings.Sizes = [new("Bad", 0, 0), null!];
        _settings.Selected = "gone";
        _settings.Options = null!;
        var model = Model();
        Assert.Single(model.Sizes);
        Assert.Same(model.Custom, model.Selected);
    }
}
