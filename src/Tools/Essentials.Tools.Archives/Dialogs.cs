using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Essentials.Core;
using Essentials.Tools.Archives.Engine;

namespace Essentials.Tools.Archives;

/// <summary>A small window in the app's colours.</summary>
public abstract class SmallWindow : Window
{
    protected SmallWindow(string title)
    {
        Title = title;
        Width = 460;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        UseLayoutRounding = true;
        FontSize = 14;
        SetResourceReference(FontFamilyProperty, "BodyFont");
        SetResourceReference(BackgroundProperty, "PanelBrush");
        SetResourceReference(ForegroundProperty, "TextBrush");
        SourceInitialized += (_, _) =>
        {
            var dark = Background is SolidColorBrush { Color: var c } && c.R + c.G + c.B < 384 ? 1 : 0;
            _ = DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, 20, ref dark, sizeof(int)); // dark title bar
        };
    }

    internal static TextBlock Text(string text, string style, double above = 0)
    {
        var block = new TextBlock { Text = text, Margin = new Thickness(0, above, 0, 0) };
        block.SetResourceReference(StyleProperty, style);
        return block;
    }

    internal static Button Button(string text, string style, Action click)
    {
        var button = new Button { Content = text, Margin = new Thickness(10, 0, 0, 0) };
        button.SetResourceReference(StyleProperty, style);
        button.Click += (_, _) => click();
        return button;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);
}

/// <summary>The password question, on its own window or inside a job's window.</summary>
internal sealed class PasswordPanel : StackPanel
{
    private readonly PasswordBox _box = new() { Margin = new Thickness(0, 14, 0, 0) };

    public PasswordPanel(string archive, bool wasWrong, Action<string?> answered)
    {
        Margin = new Thickness(24, 20, 24, 22);
        var ok = SmallWindow.Button("Unlock", "PrimaryButton", () => answered(_box.Password));
        ok.IsDefault = true;
        ok.IsEnabled = false;
        var cancel = SmallWindow.Button("Cancel", "PlainButton", () => answered(null));
        cancel.IsCancel = true;
        _box.PasswordChanged += (_, _) => ok.IsEnabled = _box.Password.Length > 0;
        System.Windows.Automation.AutomationProperties.SetName(_box, "Password");

        var message = SmallWindow.Text(wasWrong ? "That password didn't work. Capitals and spaces count." : "This archive is locked. Enter its password.", "MutedText", 4);
        if (wasWrong) message.SetResourceReference(TextBlock.ForegroundProperty, "ProblemBrush");
        Children.Add(SmallWindow.Text(archive, "HeadingText"));
        Children.Add(message);
        Children.Add(_box);
        Children.Add(new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 20, 0, 0), Children = { cancel, ok } });
        Loaded += (_, _) => { Window.GetWindow(this)?.Activate(); _box.Focus(); };
    }
}

public sealed class PasswordWindow : SmallWindow
{
    private string? _answer;

    private PasswordWindow(string archive, bool wasWrong) : base("Password") => Content = new PasswordPanel(archive, wasWrong, answer =>
    {
        _answer = answer;
        DialogResult = answer is not null;
    });

    /// <summary>Returns null when the person cancels.</summary>
    public static string? Ask(Window? owner, string archive, bool wasWrong)
    {
        var window = new PasswordWindow(archive, wasWrong);
        if (owner is { IsVisible: true }) { window.Owner = owner; window.WindowStartupLocation = WindowStartupLocation.CenterOwner; }
        else window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        return window.ShowDialog() == true ? window._answer : null;
    }
}

/// <summary>Progress for a right-click job. It closes by itself when everything went well.</summary>
public sealed class JobWindow : SmallWindow
{
    private readonly Action<string, Exception?> _log;
    private readonly JobPanel _panel = new();
    private readonly List<string> _problems = [];
    private Job? _job;
    private TaskCompletionSource<string?>? _answer;
    private bool _stopped;
    private bool _finished;

    public JobWindow(Action<string, Exception?> log) : base("Archives")
    {
        _log = log;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        _panel.Margin = new Thickness(24, 20, 24, 22);
        _panel.Cancelled += () => _stopped = true;
        Content = _panel;
        Closing += (_, args) =>
        {
            if (_finished) return;
            args.Cancel = true; // closes once the work has really stopped and cleaned up
            _stopped = true;
            _job?.Cancel();
            _answer?.TrySetResult(null);
        };
    }

    private void Watch(Job? job)
    {
        _job = job;
        if (job is not null) _panel.DataContext = job;
    }

    /// <summary>Asks inside this window. A dialog would freeze the rest of Essentials until it was answered.</summary>
    private async Task<string?> Ask(string name, bool wasWrong)
    {
        _answer = new TaskCompletionSource<string?>();
        Content = new PasswordPanel(name, wasWrong, answer => _answer.TrySetResult(answer));
        var password = await _answer.Task;
        _answer = null;
        Content = _panel;
        if (password is null) _stopped = true;
        return password;
    }

    public async Task ExtractHere(IReadOnlyList<string> files)
    {
        Show();
        string? password = null; // a batch usually shares one, so the last that worked is tried first
        foreach (var file in files)
        {
            if (_stopped) break;
            var name = Path.GetFileName(file);
            try
            {
                var result = await Job.Run($"Extracting {name}", Watch, wrong => Ask(name, wrong), (given, progress, cancel) =>
                {
                    using var archive = ArchiveFile.Open(file, given, progress, cancel);
                    var done = ExtractJob.Run(archive, Path.GetDirectoryName(archive.FilePath)!, new ExtractOptions(), given, progress, cancel);
                    if (archive.Warning is not null) done.Problems.Insert(0, $"{name}: {archive.Warning}");
                    if (done.SkippedLinks > 0) done.Problems.Add($"{name}: {done.SkippedLinks} links left out, because links can point anywhere on your PC");
                    password = given;
                    return done;
                }, password);
                if (result is not null) _problems.AddRange(result.Problems);
            }
            catch (Exception error)
            {
                _log("Extract here", error);
                _problems.Add($"{name}: {Job.Explain(error)}");
            }
        }
        Finish("Some files need a look");
    }

    public async Task Zip(IReadOnlyList<string> files)
    {
        Show();
        try
        {
            var folder = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(files[0])) ?? throw new ArchiveException("Choose “Compress with options” to compress a whole drive.");
            var result = await Job.Run("Compressing to ZIP", Watch, _ => Task.FromResult<string?>(null),
                (_, progress, cancel) => ArchiveWriter.Create(files, folder, ArchivesModel.SuggestName(files), new CompressOptions(), progress, cancel));
            if (result is not null)
            {
                _problems.AddRange(result.Problems);
                if (result.SkippedLinks > 0) _problems.Add($"{result.SkippedLinks} links were left out.");
            }
        }
        catch (Exception error)
        {
            _log("Compress to ZIP", error);
            _problems.Add(Job.Explain(error));
        }
        Finish("Not everything was compressed");
    }

    private void Finish(string heading)
    {
        _finished = true;
        if (_problems.Count == 0) { Close(); return; }
        var close = Button("Close", "PrimaryButton", Close);
        close.IsDefault = close.IsCancel = true;
        close.HorizontalAlignment = HorizontalAlignment.Right;
        close.Margin = new Thickness(0, 18, 0, 0);
        Content = new StackPanel
        {
            Margin = new Thickness(24, 20, 24, 22),
            Children = { Text(heading, "HeadingText"), new ScrollViewer { MaxHeight = 260, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = Text(string.Join("\n", _problems.Take(200)), "BodyText", 8) }, close },
        };
        Activate();
    }
}
