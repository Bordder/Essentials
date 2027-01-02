using Essentials.Core;
using Essentials.Tools.Clips.Views;

namespace Essentials.Tools.Clips;

public sealed class ClipsTool : ITool, IClipsForGames
{
    private ClipsController _controller = null!;

    public string Id => "clips";

    public void Start(IToolContext context) => _controller = new ClipsController(context);

    public object CreateView() => new ClipsView(_controller);

    public int UsualSeconds => _controller.Settings.ReplaySeconds;

    public void Begin(string game, int? seconds, bool turnOn) => _controller.BeginGame(game, seconds, turnOn);

    public void End() => _controller.EndGame();

    public void Stop() => _controller.Dispose();
}
