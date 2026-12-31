using System.Collections.Concurrent;
using Essentials.Core;

namespace Essentials.Core.Tests;

public class CommandTests
{
    [Fact]
    public void Parses_tool_action_and_files()
    {
        var file = Path.GetFullPath("a b.zip");
        Assert.True(ToolCommand.TryParse(["--tool", "archives", "--action", "extract", "--", file, "--odd name"], out var command));
        Assert.Equal(("archives", "extract"), (command.ToolId, command.Action));
        Assert.Equal([file, Path.GetFullPath("--odd name")], command.Files);
    }

    [Theory]
    [InlineData]
    [InlineData("--tray")]
    [InlineData("--tool", "archives")]
    [InlineData("--tool", "archives", "--action", "extract")]
    [InlineData("--tool", "", "--action", "extract", "--", "a")]
    [InlineData("--tool", "archives", "extract", "x", "--", "a")]
    [InlineData("--tool", "archives", "--action", "extract", "--", "")]
    public void Rejects_other_command_lines(params string[] args) => Assert.False(ToolCommand.TryParse(args, out _));

    [Fact]
    public async Task Batches_by_tool_and_action_and_drops_repeats()
    {
        var done = new ConcurrentQueue<ToolCommand>();
        using var batcher = new CommandBatcher(TimeSpan.FromMilliseconds(150), done.Enqueue);
        batcher.Add(new("archives", "extract", ["a"]));
        batcher.Add(new("image-resizer", "resize", ["p"]));
        batcher.Add(new("archives", "extract", ["b", "A"]));
        batcher.Add(new("archives", "compress", ["a"]));
        await Task.Delay(600);
        Assert.Equal(3, done.Count);
        Assert.Equal(["a", "b"], done.Single(c => c is { ToolId: "archives", Action: "extract" }).Files);

        batcher.Add(new("archives", "extract", ["a"]));
        await Task.Delay(600);
        Assert.Equal(4, done.Count);
    }

    [Fact]
    public async Task Two_hundred_launches_at_once_become_one_job()
    {
        var name = "ess-test-" + Guid.NewGuid().ToString("N")[..8];
        var done = new ConcurrentQueue<ToolCommand>();
        var problems = new ConcurrentQueue<string>();
        using var stop = new CancellationTokenSource();
        using var batcher = new CommandBatcher(TimeSpan.FromMilliseconds(500), done.Enqueue);

        // Senders start first, as they do when the app is still loading.
        var senders = Enumerable.Range(0, 200).Select(i => Task.Factory.StartNew(
            () => CommandPipe.TrySend(name, new("archives", "extract", [$"file{i}"]), TimeSpan.FromSeconds(20)), TaskCreationOptions.LongRunning)).ToArray();
        await Task.Delay(100);
        var listening = CommandPipe.ListenAsync(name, batcher.Add, (m, e) => problems.Enqueue(m + e), stop.Token);

        Assert.All(await Task.WhenAll(senders), Assert.True);
        await Task.Delay(1200);
        Assert.Empty(problems);
        Assert.Equal(200, done.Sum(c => c.Files.Length));
        Assert.Single(done);
        stop.Cancel();
        await listening.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void Sending_to_nobody_gives_up() =>
        Assert.False(CommandPipe.TrySend("ess-nobody", new("archives", "x", []), TimeSpan.FromMilliseconds(200)));
}

public class ExplorerMenuTests
{
    private static readonly Guid Id = Guid.NewGuid();

    [Fact]
    public void One_entry_goes_straight_in_the_menu()
    {
        var values = ExplorerMenuLayout.Build("archives", "Archives", [new("compress", "Compress", ExplorerMenuLayout.AnyFile, ExplorerMenuLayout.Folder)], "icon", Id);
        Assert.Contains(new(@"*\shell\Essentials.archives.compress\command", "DelegateExecute", Id.ToString("B")), values);
        Assert.Contains(new(@"Directory\shell\Essentials.archives.compress", "MultiSelectModel", "Player"), values);
        Assert.Equal([@"*\shell\Essentials.archives.compress", @"Directory\shell\Essentials.archives.compress"], ExplorerMenuLayout.TopKeys(values));
    }

    [Fact]
    public void Several_entries_share_a_submenu_in_order()
    {
        var values = ExplorerMenuLayout.Build("image-resizer", "Resize", [new("half", "50%", ".jpg"), new("custom", "Custom", ".jpg", ".png")], "icon", Id);
        const string parent = @"SystemFileAssociations\.jpg\shell\Essentials.image-resizer";
        Assert.Contains(new(parent, "SubCommands", ""), values);
        Assert.Contains(new(parent + @"\shell\00.Essentials.image-resizer.half", "MUIVerb", "50%"), values);
        Assert.Contains(new(parent + @"\shell\01.Essentials.image-resizer.custom", "MUIVerb", "Custom"), values);
        Assert.Equal([parent, @"SystemFileAssociations\.png\shell\Essentials.image-resizer.custom"], ExplorerMenuLayout.TopKeys(values));
        foreach (var key in values.Where(v => v.Name == "DelegateExecute").Select(v => v.Key.Split('\\')[^2]))
        {
            Assert.True(ExplorerMenuLayout.TryReadVerb(key, out var tool, out _));
            Assert.Equal("image-resizer", tool);
        }
    }

    [Theory]
    [InlineData("bad action", ".jpg")]
    [InlineData("ok", "jpg")]
    [InlineData("ok", @".jpg\shell")]
    [InlineData("ok", "")]
    public void Rejects_names_that_would_write_elsewhere(string action, string target) =>
        Assert.Throws<ArgumentException>(() => ExplorerMenuLayout.Build("archives", "t", [new(action, "x", target)], "icon", Id));

    [Theory]
    [InlineData(null)]
    [InlineData("open")]
    [InlineData("Essentials.archives")]
    [InlineData("Essentials..x")]
    public void Ignores_other_verbs(string? verb) => Assert.False(ExplorerMenuLayout.TryReadVerb(verb, out _, out _));
}
