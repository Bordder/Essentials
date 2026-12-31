using System.IO.Pipes;
using System.Security.Principal;
using Essentials.FileIndex;

// Usage: Essentials.FileIndex.Helper <pipe name> <drive letters, such as CD>
// The app that started this owns the pipe and is the only one that can read from it.
if (args is not [var pipeName, var letters] || !letters.All(char.IsAsciiLetterUpper) || letters.Length > 26) return 2;

try
{
    // Identification: the app may see who this is, but can't act with these rights.
    using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.Out, PipeOptions.None, TokenImpersonationLevel.Identification);
    pipe.Connect(10_000);
    using var output = new BufferedStream(pipe, 1 << 20);
    foreach (var letter in letters)
    {
        VolumeIndex? index = null;
        var problem = "";
        try
        {
            using var drive = new RawDrive(letter);
            index = NtfsTable.Read(drive, $@"{letter}:\", null, default);
        }
        catch (Exception error)
        {
            // Whatever goes wrong with one drive, the app falls back to a normal scan and the others go on.
            problem = $"{error.GetType().Name}: {error.Message}";
        }
        FastScanMessage.Write(output, letter, index, problem);
        output.Flush();
    }
    return 0;
}
catch (Exception error) when (error is IOException or TimeoutException or UnauthorizedAccessException)
{
    return 1; // the app closed or gave up, so there is nobody to tell
}
