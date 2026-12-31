namespace Essentials.Tools.Archives.Engine;

/// <summary>A failure whose message can be shown as it is.</summary>
public class ArchiveException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>The archive needs a password, or the one given is wrong.</summary>
public sealed class ArchivePasswordException(bool wasWrong)
    : ArchiveException(wasWrong ? "That password doesn't open this archive." : "This archive needs a password.")
{
    public bool WasWrong => wasWrong;
}
