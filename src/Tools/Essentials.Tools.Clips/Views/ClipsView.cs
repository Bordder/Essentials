using System.Windows;
using System.Windows.Controls;
using Essentials.Tools.Clips.Engine;
using Essentials.Tools.Clips.Windows;

namespace Essentials.Tools.Clips.Views;

/// <summary>The tool's page: the recorder with the library, or the player over it.</summary>
public sealed class ClipsView : Grid
{
    private readonly ClipsController _controller;
    private readonly HomeView _home;
    private PlayerView? _player;
    private bool _opening;

    public ClipsView(ClipsController controller)
    {
        _controller = controller;
        _home = new HomeView(controller);
        _home.OpenRequested += path => Open(path);
        _home.SendRequested += path => Open(path, toSend: true);
        Children.Add(_home);
        AllowDrop = true;
        Drop += (_, e) =>
        {
            if (e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files) Open(files[0]);
        };
        // The app drops this page when the tool is closed. A video must not play on unseen.
        Unloaded += (_, _) => ClosePlayer();
    }

    public async void Open(string path, bool toSend = false)
    {
        if (_opening) return;
        _opening = true;
        ClosePlayer();
        try
        {
            // Files on a sleeping disk or a network drive take a while to answer.
            var player = await Task.Run(() =>
            {
                Ffmpeg.Load(); // Before the sound output, which would otherwise be left running when this fails.
                return new Player(path, new SoundOutput(message => _controller.Log(message)), message => _controller.Log(message));
            });
            if (!IsLoaded) { player.Dispose(); return; }
            _player = new PlayerView(_controller, player, toSend);
        }
        catch (MediaException error)
        {
            _home.ShowProblem($"{Path.GetFileName(path)}: {error.Message}");
            return;
        }
        finally { _opening = false; }
        _home.ShowProblem(null);
        _player.CloseRequested += ClosePlayer;
        _home.Visibility = Visibility.Collapsed;
        Children.Add(_player);
    }

    private void ClosePlayer()
    {
        if (_player is not { } player) return;
        _player = null;
        player.Dispose();
        Children.Remove(player);
        _home.Visibility = Visibility.Visible;
        _home.RefreshLibrary();
    }
}
