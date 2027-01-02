using Essentials.Core;
using Essentials.Core.Backup;
using Essentials.Tools.Clips.Views;

namespace Essentials.Tools.Clips;

public sealed class ClipsTool : ITool, IBackUp
{
    private ClipsController _controller = null!;

    public string Id => "clips";

    /// <summary>Windows gives microphones new ids when it is installed again.</summary>
    public IReadOnlyList<string> ThisPcOnly => [nameof(ClipsSettings.MicrophoneId)];

    public void Start(IToolContext context) => _controller = new ClipsController(context);

    public object CreateView() => new ClipsView(_controller);

    public void Stop() => _controller.Dispose();
}
