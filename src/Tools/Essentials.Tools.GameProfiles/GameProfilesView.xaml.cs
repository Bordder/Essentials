using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Essentials.Core;
using Essentials.Games;
using Microsoft.Win32;

namespace Essentials.Tools.GameProfiles;

internal sealed partial class GameProfilesView : UserControl
{
    private static readonly (string Text, int Seconds)[] Lengths =
        [("5 seconds", 5), ("10 seconds", 10), ("15 seconds", 15), ("30 seconds", 30), ("1 minute", 60), ("2 minutes", 120), ("5 minutes", 300), ("10 minutes", 600), ("20 minutes", 1200)];

    /// <summary>A row in either list. The profile's own properties change, so the list gets new rows each time.</summary>
    private sealed record Row(string Name, string Summary, GameProfile? Profile = null, string Key = "", string ExePath = "");

    private readonly GameProfilesTool _tool;
    private readonly DispatcherTimer _saveSoon = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private GameProfile? _profile;
    private IReadOnlyList<AppLevel> _apps = [];
    private Row[] _choices = [];
    private bool _filling;

    public GameProfilesView(GameProfilesTool tool)
    {
        _tool = tool;
        InitializeComponent();
        _saveSoon.Tick += (_, _) => SaveNow();
        ClipLength.ItemsSource = Lengths.Select(l => l.Text);
        _profile = tool.Settings.Profiles.FirstOrDefault();
        ShowList();
        ShowEditor();
    }

    private ProfileSettings Settings => _tool.Settings;

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _tool.Changed += ShowNow;
        ShowNow();
        ShowEditor(); // what other tools offer may have changed in the meantime
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _tool.Changed -= ShowNow;
        SaveNow();
    }

    private static Visibility When(bool shown) => shown ? Visibility.Visible : Visibility.Collapsed;

    // ---- What is going on ----

    private RunningGame? NowGame => _tool.Running.FirstOrDefault();

    private void ShowNow()
    {
        AllOn.IsChecked = Settings.On;
        var game = NowGame;
        var hasProfile = game is not null && Settings.Profiles.Any(p => p.Key == game.Key);
        NowButtons.Visibility = When(game is not null && _tool.Game is null);
        NowAdd.Visibility = When(!hasProfile);
        (NowTitle.Text, NowText.Text) = (game, _tool.Game) switch
        {
            (_, { } playing) => ($"Playing {playing.Name}", _tool.Active.Count == 0 ? "Its profile is on, but it changes nothing yet."
                : $"Its profile is on: {string.Join(", ", _tool.Active)}. Everything goes back when you quit."),
            ({ } running, _) when !Settings.On => ($"Playing {running.Name}", "Profiles are switched off."),
            ({ } running, _) => ($"Playing {running.Name}", hasProfile ? "Its profile is switched off." : "It has no profile, so nothing changes."),
            _ => ("No game is running", Settings.Profiles.Count == 0 ? "Add a game and choose what should change while you play it." : "A profile comes on by itself when you start its game."),
        };
        if (_tool.Problem is { } problem) NowText.Text += " " + problem;
        ShowPermission();
    }

    private void OnAllOnClick(object sender, RoutedEventArgs e)
    {
        Settings.On = AllOn.IsChecked == true;
        _tool.Save();
    }

    private void OnNowAddClick(object sender, RoutedEventArgs e)
    {
        if (NowGame is { } game) Open(_tool.Add(game.Key, game.Name, game.ExePath));
    }

    private void OnNowNotClick(object sender, RoutedEventArgs e)
    {
        if (NowGame is not { } game) return;
        _tool.IsNotAGame(game.Key, game.Name);
        if (_profile?.Key == game.Key) _profile = Settings.Profiles.FirstOrDefault();
        ShowList();
        ShowEditor();
        if (Adder.IsVisible) ShowNotGames();
    }

    // ---- The list ----

    private void ShowList()
    {
        var before = _filling;
        _filling = true;
        var rows = Settings.Profiles.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).Select(p => new Row(p.Name, p.Summary, p)).ToArray();
        List.ItemsSource = rows;
        List.SelectedItem = Array.Find(rows, r => r.Profile == _profile);
        _filling = before;
    }

    private void OnSelected(object sender, SelectionChangedEventArgs e)
    {
        if (!_filling && List.SelectedItem is Row { Profile: { } profile }) Open(profile);
    }

    private void Open(GameProfile profile)
    {
        SaveNow();
        _profile = profile;
        Adder.Visibility = Visibility.Collapsed;
        ShowList();
        ShowEditor();
    }

    // ---- One game ----

    private void ShowEditor()
    {
        if (_profile is not { } p)
        {
            Editor.Visibility = Visibility.Collapsed;
            if (!Adder.IsVisible) ShowAdder();
            return;
        }
        _filling = true;
        Editor.Visibility = When(Adder.Visibility != Visibility.Visible);
        if (GameName.Text != p.Name) GameName.Text = p.Name;
        ProfileOn.IsChecked = p.On;

        ChangeOverlay.IsChecked = p.ChangeOverlay;
        OverlayChoice.ItemsSource = new[] { "Show it, with its usual look", "Show it, with a look for this game", "Hide it" };
        OverlayChoice.SelectedIndex = !p.OverlayOn ? 2 : p.OverlayLook is null ? 0 : 1;
        ChangeVolumes.IsChecked = p.ChangeVolumes;
        ShowVolumes();
        ChangeClips.IsChecked = p.ChangeClips;
        ClipLength.SelectedIndex = Array.FindIndex(Lengths, l => l.Seconds >= p.ClipSeconds) is var at and >= 0 ? at : Lengths.Length - 1;
        ClippingOn.IsChecked = p.TurnClippingOn;
        ChangeWindows.IsChecked = p.ChangeWindows;
        ShowArrangements();
        _filling = false;
        ShowParts();
    }

    private void ShowParts()
    {
        if (_profile is not { } p) return;
        // A tool that could not start leaves its part without anything to switch.
        ChangeOverlay.IsEnabled = _tool.Overlay is not null;
        ChangeVolumes.IsEnabled = _tool.Volumes is not null;
        ChangeClips.IsEnabled = _tool.Clips is not null;
        ChangeWindows.IsEnabled = _tool.Windows is not null;
        OverlayBox.Visibility = When(p.ChangeOverlay);
        VolumesBox.Visibility = When(p.ChangeVolumes);
        ClipsBox.Visibility = When(p.ChangeClips);
        WindowsBox.Visibility = When(p.ChangeWindows);

        var ownLook = p is { OverlayOn: true, OverlayLook: not null };
        LookText.Text = !ownLook ? "" : $"Saved look: {_tool.Overlay?.Describe(p.OverlayLook!) ?? "can't be read, so the usual look is used"}. To change it, set up the overlay in Game Overlay the way you want it here, then save it again.";
        LookButton.Content = "Save how the overlay looks now";
        LookButton.Visibility = When(ownLook);
        ShowPermission();
    }

    private void ShowPermission()
    {
        var needed = _profile is { ChangeOverlay: true, OverlayOn: true } p && _tool.Overlay?.NeedsPermission(p.OverlayLook) == true;
        PermissionButton.Visibility = When(needed);
        PermissionText.Text = needed ? "The frame rate needs Windows' permission once each time Essentials starts. Without it the overlay shows a dash there, because a profile never puts that question on top of your game." : "";
    }

    private void OnPermissionClick(object sender, RoutedEventArgs e)
    {
        _tool.Overlay?.AskPermission();
        // The answer comes from Windows at some point. Looking again is enough to hide the button.
        var look = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        var left = 30;
        look.Tick += (_, _) =>
        {
            ShowPermission();
            if (!PermissionButton.IsVisible || --left == 0) look.Stop();
        };
        look.Start();
    }

    private void OnChanged(object sender, RoutedEventArgs e)
    {
        if (_filling || _profile is not { } p) return;
        p.On = ProfileOn.IsChecked == true;

        p.ChangeOverlay = ChangeOverlay.IsChecked == true;
        p.OverlayOn = OverlayChoice.SelectedIndex != 2;
        // "Hide it" keeps the saved look for when the person changes their mind.
        if (OverlayChoice.SelectedIndex == 0) p.OverlayLook = null;
        else if (OverlayChoice.SelectedIndex == 1) p.OverlayLook ??= _tool.Overlay?.Look;

        p.ChangeVolumes = ChangeVolumes.IsChecked == true;
        p.ChangeClips = ChangeClips.IsChecked == true;
        if (sender == ChangeClips && p.ChangeClips && _tool.Clips is { } clips)
        {
            // Starts from what the person uses now.
            _filling = true;
            ClipLength.SelectedIndex = Array.FindIndex(Lengths, l => l.Seconds >= clips.UsualSeconds) is var at and >= 0 ? at : Lengths.Length - 1;
            _filling = false;
        }
        if (sender == ChangeClips || sender == ClipLength) p.ClipSeconds = Lengths[Math.Max(0, ClipLength.SelectedIndex)].Seconds;
        p.TurnClippingOn = ClippingOn.IsChecked == true;
        p.ChangeWindows = ChangeWindows.IsChecked == true;
        if (ArrangementBox.SelectedItem is string name) p.Arrangement = name;
        ShowWindowsNote();

        if (sender == ChangeVolumes && p.ChangeVolumes && p.Volumes.Count == 0) SetLevel(new AppLevel(GameProfile.TheGame, "The game itself", 1, false));
        ShowParts();
        SaveNow(force: true);
    }

    private void OnNameChanged(object sender, TextChangedEventArgs e)
    {
        if (_filling || _profile is null || GameName.Text.Trim().Length == 0) return;
        _profile.Name = GameName.Text.Trim();
        SaveLater();
    }

    private void OnLookClick(object sender, RoutedEventArgs e)
    {
        if (_profile is null || _tool.Overlay is null) return;
        _profile.OverlayLook = _tool.Overlay.Look;
        ShowParts();
        SaveNow(force: true);
    }

    private void OnDeleteClick(object sender, RoutedEventArgs e)
    {
        if (_profile is null) return;
        _saveSoon.Stop();
        _tool.Remove(_profile);
        _profile = Settings.Profiles.FirstOrDefault();
        ShowList();
        ShowEditor();
    }

    /// <summary>Sliders move many times a second, so they are saved a moment after they stop.</summary>
    private void SaveLater()
    {
        _saveSoon.Stop();
        _saveSoon.Start();
    }

    private void SaveNow(bool force = false)
    {
        if (!force && !_saveSoon.IsEnabled) return;
        _saveSoon.Stop();
        _tool.Save();
        ShowList();
    }

    // ---- Volumes ----

    private void SetLevel(AppLevel level)
    {
        if (_profile is not { } p) return;
        var at = p.Volumes.FindIndex(v => v.App.Equals(level.App, StringComparison.OrdinalIgnoreCase));
        if (at >= 0) p.Volumes[at] = level;
        else
        {
            p.Volumes.Add(level);
            ShowVolumes();
        }
    }

    private void ShowVolumes()
    {
        VolumeRows.Children.Clear();
        foreach (var level in _profile?.Volumes ?? []) VolumeRows.Children.Add(VolumeRow(level));
        ShowApps();
    }

    private FrameworkElement VolumeRow(AppLevel first)
    {
        var level = first;
        var row = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
        var remove = new Button { Content = "Remove", Style = (Style)FindResource("Small"), Margin = new Thickness(12, 0, 0, 0) };
        System.Windows.Automation.AutomationProperties.SetName(remove, $"Remove {first.Name}");
        var mute = new CheckBox { Content = "Mute", IsChecked = first.Muted, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
        var name = Text(first.Name, "BodyText", 130);
        var percent = Text("", "BodyText", 44);
        percent.TextAlignment = TextAlignment.Right;
        var slider = new Slider { Maximum = 100, Value = Math.Round(first.Volume * 100), SmallChange = 2, LargeChange = 10, IsMoveToPointEnabled = true, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
        System.Windows.Automation.AutomationProperties.SetName(slider, $"Volume of {first.Name}");
        DockPanel.SetDock(name, Dock.Left);
        foreach (var right in new FrameworkElement[] { remove, mute, percent }) DockPanel.SetDock(right, Dock.Right);
        foreach (var part in new UIElement[] { name, remove, mute, percent, slider }) row.Children.Add(part);

        slider.ValueChanged += (_, _) => Update(level with { Volume = Math.Round(slider.Value) / 100 });
        mute.Click += (_, _) => Update(level with { Muted = mute.IsChecked == true });
        remove.Click += (_, _) =>
        {
            _profile?.Volumes.RemoveAll(v => v.App == level.App);
            ShowVolumes();
            SaveNow(force: true);
        };
        Show();
        return row;

        void Update(AppLevel changed)
        {
            level = changed;
            SetLevel(level);
            Show();
            SaveLater();
        }

        void Show()
        {
            percent.Text = $"{level.Volume * 100:0}%";
            slider.Opacity = level.Muted ? 0.45 : 1;
        }

        TextBlock Text(string text, string style, double width) => new()
        {
            Text = text, Style = (Style)FindResource(style), Width = width, TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center, ToolTip = text.Length > 16 ? text : null,
        };
    }

    private void ShowApps()
    {
        var before = _filling;
        _filling = true;
        string[] first = ["Add an app"];
        AppLevel[] free = [.. _apps.Prepend(new AppLevel(GameProfile.TheGame, "The game itself", 1, false)).Where(a => _profile?.Volumes.Any(v => v.App.Equals(a.App, StringComparison.OrdinalIgnoreCase)) != true)];
        AddApp.Tag = free;
        AddApp.ItemsSource = first.Concat(free.Select(a => a.Name)).ToArray();
        AddApp.SelectedIndex = 0;
        _filling = before;
    }

    private async void OnAppsOpened(object? sender, EventArgs e)
    {
        if (_tool.Volumes is null) return;
        var apps = await _tool.Volumes.AppsWithSoundAsync();
        if (apps.SequenceEqual(_apps)) return;
        _apps = apps;
        ShowApps();
    }

    private void OnAppChosen(object sender, SelectionChangedEventArgs e)
    {
        if (_filling || AddApp.SelectedIndex <= 0 || AddApp.Tag is not AppLevel[] free) return;
        SetLevel(free[AddApp.SelectedIndex - 1]);
        SaveNow(force: true);
    }

    // ---- Windows ----

    private void ShowArrangements()
    {
        var names = _tool.Windows?.Arrangements ?? [];
        ArrangementBox.ItemsSource = names;
        ArrangementBox.IsEnabled = names.Count > 0;
        ArrangementBox.SelectedItem = names.Contains(_profile?.Arrangement) ? _profile!.Arrangement : null;
        ShowWindowsNote();
    }

    private void ShowWindowsNote(string? problem = null) => WindowsNote.Text = problem
        ?? (_profile?.Arrangement is { Length: > 0 } chosen && ArrangementBox.SelectedItem is null ? $"\"{chosen}\" was deleted in Window Manager. Choose another one." :
            "Put your other windows where you want them during this game, then save that. The game's own window is never moved. Your saved ones are also in Window Manager, under Arrangements.");

    private void OnSaveWindowsClick(object sender, RoutedEventArgs e)
    {
        if (_profile is null || _tool.Windows is null) return;
        if (_tool.Windows.SaveArrangement(_profile.Name) is not { } name)
        {
            ShowWindowsNote("There are no open windows to save.");
            return;
        }
        _profile.Arrangement = name;
        _filling = true;
        ShowArrangements();
        _filling = false;
        SaveNow(force: true);
    }

    // ---- Adding a game ----

    private void OnAddClick(object sender, RoutedEventArgs e)
    {
        SaveNow();
        List.SelectedItem = null;
        ShowAdder();
        Query.Focus();
    }

    private async void ShowAdder()
    {
        Editor.Visibility = Visibility.Collapsed;
        Adder.Visibility = Visibility.Visible;
        Query.Clear();
        ShowNotGames();
        AdderNote.Text = "Looking for games…";
        var (installed, open) = await Task.Run(() => (GameWatcher.Shared.Installed(), GameWatcher.Shared.Open()));
        _choices =
        [
            .. installed.DistinctBy(g => g.Key).OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase).Select(g => new Row(g.Name, "Installed game", Key: g.Key)),
            .. open.Where(o => installed.All(g => !o.ExePath.StartsWith(g.Folder + "\\", StringComparison.OrdinalIgnoreCase))).Select(o => new Row(o.Name, $"Open now: {System.IO.Path.GetFileName(o.ExePath)}", ExePath: o.ExePath)),
        ];
        ShowChoices();
    }

    private void ShowChoices()
    {
        var words = Query.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var found = _choices.Where(c => words.All(w => c.Name.Contains(w, StringComparison.CurrentCultureIgnoreCase))).ToArray();
        Choices.ItemsSource = found;
        AdderNote.Text = found.Length > 0 ? "Not in the list? Start the game and come back, or press Browse and pick its program."
            : _choices.Length == 0 ? "No installed games were found. Start the game and come back, or press Browse and pick its program."
            : "Nothing has that name. Press Browse to pick the game's program.";
    }

    private void ShowNotGames()
    {
        NotGames.ItemsSource = Settings.NotGames.ToArray();
        NotGamesBox.Visibility = When(Settings.NotGames.Count > 0);
    }

    private void OnQueryChanged(object sender, TextChangedEventArgs e)
    {
        QueryHint.Visibility = When(Query.Text.Length == 0);
        ShowChoices();
    }

    private void OnChoiceClick(object sender, MouseButtonEventArgs e)
    {
        if (ItemsControl.ContainerFromElement(Choices, (DependencyObject)e.OriginalSource) is ListBoxItem { Content: Row row }) Choose(row);
    }

    private void OnChoiceKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || Choices.SelectedItem is not Row row) return;
        e.Handled = true;
        Choose(row);
    }

    private async void Choose(Row row)
    {
        if (row.ExePath.Length == 0) Open(_tool.Add(row.Key, row.Name, ""));
        else await ChooseProgram(row.ExePath);
    }

    private async Task ChooseProgram(string path)
    {
        var chosen = await Task.Run(() => GameWatcher.Shared.Choose(path));
        Open(_tool.Add(chosen.Key, chosen.Name, chosen.ExePath));
    }

    private async void OnBrowseClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "Pick the game's program", Filter = "Programs|*.exe" };
        if (dialog.ShowDialog() == true) await ChooseProgram(dialog.FileName);
    }

    private void OnIsGameClick(object sender, RoutedEventArgs e)
    {
        Settings.NotGames.Remove((NotAGame)((FrameworkElement)sender).DataContext);
        _tool.Save();
        ShowNotGames();
    }
}
