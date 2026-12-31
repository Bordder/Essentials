using System.Diagnostics.CodeAnalysis;

namespace Essentials.Core;

/// <summary>
/// Work handed to a tool from outside the app, such as a right-click menu entry:
/// <c>Essentials.exe --tool archives --action extract-here -- "C:\a.zip" "C:\b.zip"</c>
/// </summary>
public sealed record ToolCommand(string ToolId, string Action, string[] Files)
{
    public const string ToolArgument = "--tool";

    /// <summary>Everything after a bare <c>--</c> is a file, so names that start with a dash are safe.</summary>
    public static bool TryParse(IReadOnlyList<string> args, [NotNullWhen(true)] out ToolCommand? command)
    {
        command = null;
        if (args.Count < 5 || args[0] != ToolArgument || args[2] != "--action" || args[4] != "--") return false;
        if (string.IsNullOrWhiteSpace(args[1]) || string.IsNullOrWhiteSpace(args[3])) return false;
        try
        {
            // Relative paths belong to the process that was launched, so they are resolved there.
            command = new ToolCommand(args[1], args[3], [.. args.Skip(5).Select(Path.GetFullPath)]);
            return true;
        }
        catch (Exception error) when (error is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }
}

/// <summary>Implement this beside <see cref="ITool"/> to receive commands from outside the app.</summary>
public interface IToolCommands
{
    /// <summary>
    /// Called on the UI thread, after Start. Files that Explorer sent as separate launches arrive
    /// together in one call. The app may be hidden, so show your own window if you need one, or
    /// call <see cref="IToolContext.OpenPage"/>. Return quickly and do slow work with Task.Run.
    /// </summary>
    void Run(string action, IReadOnlyList<string> files);
}
