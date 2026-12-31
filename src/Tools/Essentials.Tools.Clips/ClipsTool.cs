using Essentials.Core;
using Essentials.Tools.Clips.Views;

namespace Essentials.Tools.Clips;

public sealed class ClipsTool : ITool
{
    private ClipsController _controller = null!;

    public string Id => "clips";

    public void Start(IToolContext context) => _controller = new ClipsController(context);

    public object CreateView() => new ClipsView(_controller);

    public void Stop() => _controller.Dispose();
}
