using System.Text;

namespace Essentials.FileIndex;

/// <summary>What the administrator helper sends for each drive: the letter, then the index or what went wrong.</summary>
public static class FastScanMessage
{
    private const int LongestProblem = 4096;

    public static void Write(Stream stream, char letter, VolumeIndex? index, string problem)
    {
        var text = Encoding.UTF8.GetBytes(problem.Length > 1000 ? problem[..1000] : problem);
        stream.WriteByte((byte)letter);
        stream.WriteByte(index is null ? (byte)0 : (byte)1);
        if (index is not null) { index.Save(stream, default); return; }
        stream.Write(BitConverter.GetBytes(text.Length));
        stream.Write(text);
    }

    public static (char Letter, VolumeIndex? Index, string Problem) Read(Stream stream)
    {
        Span<byte> start = stackalloc byte[2];
        stream.ReadExactly(start);
        if (start[1] == 1) return ((char)start[0], VolumeIndex.Load(stream, out _), "");
        Span<byte> length = stackalloc byte[4];
        stream.ReadExactly(length);
        var size = BitConverter.ToInt32(length);
        if (size is < 0 or > LongestProblem) throw new InvalidDataIOException("The helper sent something unexpected.");
        var text = new byte[size];
        stream.ReadExactly(text);
        return ((char)start[0], null, Encoding.UTF8.GetString(text));
    }
}
