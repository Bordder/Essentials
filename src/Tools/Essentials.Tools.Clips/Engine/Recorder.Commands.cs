namespace Essentials.Tools.Clips.Engine;

public sealed partial class Recorder
{
    // ---- What the person can ask for ----

    /// <summary>Starts a clip at the next key frame, which is requested right away.</summary>
    public void BeginRecording(string path)
    {
        Post(() => _recording = new Recording(path));
        _wantKey = true;
    }

    /// <summary>Ends the clip and returns its path once the file is complete.</summary>
    public async Task<string> EndRecording()
    {
        // The last moment of sound is still on its way.
        await Task.Delay(TimeSpan.FromSeconds(AudioDelay + 0.1)).ConfigureAwait(false);
        var result = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!Post(() => FinishRecording(result))) result.TrySetException(new MediaException("The recording had already ended."));
        return await result.Task.ConfigureAwait(false);
    }

    /// <summary>Saves the last moments and returns how many seconds the clip holds.</summary>
    public async Task<double> SaveReplay(string path, double seconds)
    {
        await Task.Delay(TimeSpan.FromSeconds(AudioDelay)).ConfigureAwait(false);
        var taken = new TaskCompletionSource<PacketStore.Snapshot?>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!Post(() => { try { taken.SetResult(_store?.Take(seconds)); } catch (Exception error) { taken.SetException(error); } }))
            taken.TrySetResult(null);
        using var snapshot = await taken.Task.ConfigureAwait(false)
            ?? throw new MediaException("Nothing has been captured yet. Try again in a second.");
        await Task.Run(() => SaveOrDelete(path, () => snapshot.Save(path))).ConfigureAwait(false);
        return snapshot.Seconds;
    }

    private static void SaveOrDelete(string path, Action save)
    {
        try { save(); }
        catch
        {
            try { File.Delete(path); } catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
            throw;
        }
    }
}
