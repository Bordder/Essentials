using System.IO;
using System.Security.Cryptography;
using System.Text.Json;

namespace Essentials.Tools.ClipboardHistory;

/// <summary>Keeps the history on this PC, encrypted. Safe to call from several threads.</summary>
public sealed class HistoryStore
{
    private readonly string _index;
    private readonly string _pictures;
    private readonly Func<byte[], byte[]> _lock;
    private readonly Func<byte[], byte[]> _unlock;
    private readonly Action<string, Exception?> _log;
    private readonly object _gate = new();
    private bool _unreadable;

    public HistoryStore(string folder, Func<byte[], byte[]> encrypt, Func<byte[], byte[]> decrypt, Action<string, Exception?> log)
    {
        _index = Path.Combine(folder, "history.dat");
        _pictures = Path.Combine(folder, "pictures");
        (_lock, _unlock, _log) = (encrypt, decrypt, log);
    }

    private string Damaged => _index + ".bad";

    public IReadOnlyList<Entry> Load()
    {
        lock (_gate)
        {
            if (!File.Exists(_index)) return [];
            try
            {
                return JsonSerializer.Deserialize<List<Entry>>(_unlock(File.ReadAllBytes(_index))) ?? [];
            }
            catch (Exception error) when (error is JsonException or CryptographicException)
            {
                _log("The saved history can't be read. It was set aside and a new one started", error);
                Try("set the old history aside", () => File.Move(_index, Damaged, overwrite: true));
                return [];
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // The file may be fine, so it must not be replaced with an empty one.
                _log("Could not open the saved history. This session won't be saved", error);
                _unreadable = true;
                return [];
            }
        }
    }

    public void Save(IReadOnlyList<Entry> entries)
    {
        lock (_gate)
        {
            if (_unreadable) return;
            Try("save the history", () =>
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_index)!);
                var temporary = _index + ".tmp";
                File.WriteAllBytes(temporary, _lock(JsonSerializer.SerializeToUtf8Bytes(entries)));
                File.Move(temporary, _index, overwrite: true);
            });
        }
    }

    /// <summary>Removes the saved list, also a damaged one that was set aside.</summary>
    public void DeleteIndex()
    {
        lock (_gate)
            foreach (var file in new[] { _index, Damaged, _index + ".tmp" }) Try("delete the history", () => File.Delete(file));
    }

    public void DeleteDamaged()
    {
        lock (_gate) Try("delete the damaged history", () => File.Delete(Damaged));
    }

    public bool SavePicture(string id, byte[] png) => Try("save a picture", () =>
    {
        Directory.CreateDirectory(_pictures);
        File.WriteAllBytes(PicturePath(id), _lock(png));
    });

    public byte[]? ReadPicture(string id)
    {
        byte[]? png = null;
        Try("read a picture", () => png = _unlock(File.ReadAllBytes(PicturePath(id))));
        return png;
    }

    public void DeletePicture(string id) => Try("delete a picture", () =>
    {
        if (Directory.Exists(_pictures)) File.Delete(PicturePath(id));
    });

    /// <summary>Deletes pictures that no entry points to, such as after a crash.</summary>
    public void DeleteOtherPictures(IReadOnlyList<Entry> entries)
    {
        if (_unreadable || !Directory.Exists(_pictures)) return;
        var wanted = entries.Select(e => e.Id).ToHashSet();
        Try("tidy the pictures", () =>
        {
            foreach (var file in Directory.EnumerateFiles(_pictures, "*.dat"))
                if (!wanted.Contains(Path.GetFileNameWithoutExtension(file))) File.Delete(file);
        });
    }

    private string PicturePath(string id) => Path.Combine(_pictures, id + ".dat");

    private bool Try(string what, Action action)
    {
        try
        {
            action();
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or CryptographicException)
        {
            _log($"Could not {what}", error);
            return false;
        }
    }
}
