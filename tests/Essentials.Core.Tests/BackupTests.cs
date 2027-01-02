using System.Text.Json.Nodes;
using Essentials.Core.Backup;
using Essentials.Core.Updates;

namespace Essentials.Core.Tests;

public sealed class BackupTests : IDisposable
{
    private sealed class Plain(string id) : ITool
    {
        public string Id => id;
        public void Start(IToolContext context) { }
        public object CreateView() => new();
        public void Stop() { }
    }

    private sealed class WithMore(string id) : ITool, IBackUp
    {
        public string Id => id;
        public bool On = true;
        public bool Fails;
        public void Start(IToolContext context) { }
        public object CreateView() => new();
        public void Stop() { }
        public IReadOnlyList<string> ThisPcOnly => ["Originals"];
        public JsonNode? BackUp() => Fails ? throw new InvalidOperationException() : new JsonObject { ["On"] = On };
        public string? Restore(JsonNode saved)
        {
            On = (bool)saved["On"]!;
            return Fails ? "It failed." : null;
        }
    }

    private static readonly AppVersion Current = Parse("1.0.0-beta7");
    private static readonly UserFolders OldPc = Folders("Al"), NewPc = Folders("Somebody");

    private readonly string _root = Directory.CreateTempSubdirectory().FullName;
    private readonly WithMore _more = new("taskbar");
    private readonly ITool[] _tools;

    public BackupTests() => _tools = [new Plain("clips"), _more, new Plain("archives")];

    public void Dispose() => Directory.Delete(_root, true);

    private static AppVersion Parse(string text) => AppVersion.TryParse(text, out var version) ? version : throw new ArgumentException(text);

    private static UserFolders Folders(string user) => new(new Dictionary<string, string>
    {
        ["UserProfile"] = $@"C:\Users\{user}",
        ["MyVideos"] = $@"C:\Users\{user}\Videos",
    });

    private string PathOf(string? tool) => Path.Combine(_root, tool is null ? "" : Path.Combine("tools", tool), "settings.json");

    private void Put(string? tool, string json)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(PathOf(tool))!);
        File.WriteAllText(PathOf(tool), json);
    }

    private JsonNode Saved(string? tool) => JsonNode.Parse(File.ReadAllText(PathOf(tool)))!;

    private SettingsBackup Collect(Action<ITool, Exception>? problem = null, string version = "1.0.0-beta7") =>
        SettingsBackup.Collect(_root, _tools, _tools.ToHashSet(), version, true, OldPc, problem ?? ((_, error) => throw error));

    private SettingsBackup ThroughFile(SettingsBackup backup)
    {
        var path = Path.Combine(_root, "backup.json");
        backup.Write(path);
        return SettingsBackup.Read(path, Current);
    }

    private void AssertRefused(string contents, string says)
    {
        var path = Path.Combine(_root, "backup.json");
        File.WriteAllText(path, contents);
        Assert.Contains(says, Assert.Throws<BackupException>(() => SettingsBackup.Read(path, Current)).Message);
    }

    [Fact]
    public void Every_setting_comes_back_including_ones_nobody_listed()
    {
        Put(null, """{"Theme":"Dark"}""");
        Put("clips", """{"Fps":60,"SomethingNew":{"Deep":[1,null,"é <b>"]}}""");
        var backup = ThroughFile(Collect());
        Put(null, """{"Theme":"Light"}""");
        Put("clips", "{}");

        backup.Apply(_root, _tools, OldPc);

        Assert.True(backup.StartWithWindows);
        Assert.Equal("Dark", (string?)Saved(null)["Theme"]);
        Assert.Equal("""{"Fps":60,"SomethingNew":{"Deep":[1,null,"\u00E9 \u003Cb\u003E"]}}""", Saved("clips").ToJsonString());
    }

    [Fact]
    public void A_tool_that_used_its_defaults_goes_back_to_them()
    {
        var backup = ThroughFile(Collect());
        Put("clips", """{"Fps":30}""");
        backup.Apply(_root, _tools, OldPc);
        Assert.False(File.Exists(PathOf("clips")));
    }

    [Fact]
    public void A_tool_newer_than_the_backup_keeps_its_settings()
    {
        var backup = ThroughFile(Collect());
        Put("screenshots", """{"A":1}""");
        backup.Apply(_root, [.. _tools, new Plain("screenshots")], OldPc);
        Assert.Equal(1, (int?)Saved("screenshots")["A"]);
    }

    [Fact]
    public void What_belongs_to_this_PC_is_not_saved_and_stays_through_a_restore()
    {
        Put("taskbar", """{"Originals":{"old":1},"Setups":["a"]}""");
        var backup = ThroughFile(Collect());
        Assert.DoesNotContain("Originals", File.ReadAllText(Path.Combine(_root, "backup.json")));

        Put("taskbar", """{"Originals":{"new":2},"Setups":[]}""");
        backup.Apply(_root, _tools, OldPc);
        Assert.Equal("""{"Setups":["a"],"Originals":{"new":2}}""", Saved("taskbar").ToJsonString());

        File.Delete(PathOf("taskbar"));
        backup.Apply(_root, _tools, OldPc);
        Assert.Equal("""{"Setups":["a"]}""", Saved("taskbar").ToJsonString());
    }

    [Fact]
    public void A_backup_without_settings_still_keeps_what_belongs_to_this_PC()
    {
        var backup = ThroughFile(Collect());
        Put("taskbar", """{"Originals":{"new":2},"Setups":["a"]}""");
        backup.Apply(_root, _tools, OldPc);
        Assert.Equal("""{"Originals":{"new":2}}""", Saved("taskbar").ToJsonString());
    }

    [Fact]
    public void Folders_follow_the_person_to_another_user_name()
    {
        Put("clips", """
            {"Folder":"C:\\Users\\al\\Videos\\Essentials","Other":"C:\\Users\\Alex\\x","Drive":"D:\\Clips",
             "Args":"--in \"C:\\Users\\Al\\a b\" --out \"C:\\Users\\Al\"","Keys":{"C:\\Users\\Al\\g.exe":1},"Pin":"file:C:\\Users\\Al\\b"}
            """);
        var backup = ThroughFile(Collect());
        Assert.DoesNotContain(@"Users\\Al\\", File.ReadAllText(Path.Combine(_root, "backup.json")), StringComparison.OrdinalIgnoreCase);

        backup.Apply(_root, _tools, NewPc);

        var clips = Saved("clips");
        Assert.Equal(@"C:\Users\Somebody\Videos\Essentials", (string?)clips["Folder"]);
        Assert.Equal(@"C:\Users\Alex\x", (string?)clips["Other"]);
        Assert.Equal(@"D:\Clips", (string?)clips["Drive"]);
        Assert.Equal("""--in "C:\Users\Somebody\a b" --out "C:\Users\Somebody" """.TrimEnd(), (string?)clips["Args"]);
        Assert.Equal(1, (int?)clips["Keys"]![@"C:\Users\Somebody\g.exe"]);
        Assert.Equal(@"file:C:\Users\Somebody\b", (string?)clips["Pin"]);
    }

    [Fact]
    public void Settings_outside_the_file_go_through_the_tool()
    {
        var backup = ThroughFile(Collect());
        _more.On = false;
        Assert.Empty(backup.RestoreOutside(_tools, OldPc, (_, error) => throw error));
        Assert.True(_more.On);
        _more.Fails = true;
        Assert.Equal(["It failed."], backup.RestoreOutside(_tools, OldPc, (_, error) => throw error));
    }

    [Fact]
    public void A_tool_that_cannot_answer_is_reported_and_left_alone_later()
    {
        _more.Fails = true;
        ITool? reported = null;
        var backup = ThroughFile(Collect((tool, _) => reported = tool));
        Assert.Same(_more, reported);
        _more.On = false;
        backup.RestoreOutside(_tools, OldPc, (_, error) => throw error);
        Assert.False(_more.On);
    }

    [Theory]
    [InlineData("")]
    [InlineData("hello")]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("[1]")]
    [InlineData("""{"Theme":"Dark"}""")]
    [InlineData("""{"EssentialsBackup":1,"Backup":null}""")]
    [InlineData("""{"EssentialsBackup":1,"Backup":{"Version":"1.0.0"}}""")]
    [InlineData("""{"EssentialsBackup":1,"Backup":{"Version":"x","Tools":{}}}""")]
    [InlineData("""{"EssentialsBackup":1,"Backup":{"Version":"1.0.0-beta7","Tools":{"clips":null}}}""")]
    [InlineData("""{"EssentialsBackup":1,"Backup":{"Version":"1.0.0-beta7","Tools":{"clips":{"Settings":[1]}}}}""")]
    public void Other_files_are_refused(string contents) => AssertRefused(contents, "isn't an Essentials backup");

    [Fact]
    public void A_backup_from_a_newer_version_asks_for_the_update()
    {
        AssertRefused("""{"EssentialsBackup":1,"Backup":{"Version":"1.0.0-beta10","Tools":{}}}""", "Update Essentials first");
        AssertRefused("""{"EssentialsBackup":2,"Backup":{"Version":"1.0.0-beta7","Tools":{}}}""", "Update Essentials first");
    }

    [Fact]
    public void Damaged_settings_stop_the_backup()
    {
        Put("clips", "{oops");
        Assert.Contains("damaged", Assert.Throws<BackupException>(() => Collect()).Message);
    }

    [Fact]
    public void A_restore_can_be_undone_and_waits_only_once()
    {
        var queue = new RestoreQueue(_root);
        Assert.Null(queue.Before);
        Assert.Null(queue.Take(Current));

        Put("clips", """{"Fps":30}""");
        var chosen = ThroughFile(Collect());
        Put("clips", """{"Fps":120}""");
        queue.Add(chosen, Collect());
        queue.Take(Current)!.Apply(_root, _tools, OldPc);
        Assert.Equal(30, (int?)Saved("clips")["Fps"]);
        Assert.Null(queue.Take(Current));

        queue.Add(SettingsBackup.Read(queue.Before!, Current), Collect());
        queue.Take(Current)!.Apply(_root, _tools, OldPc);
        Assert.Equal(120, (int?)Saved("clips")["Fps"]);
        Assert.Equal(30, (int?)SettingsBackup.Read(queue.Before!, Current).Tools["clips"].Settings!["Fps"]);
    }
}
