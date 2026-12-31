using System.Globalization;
using System.Text;

namespace Essentials.Tools.AppLauncher;

public sealed record Match(double Score, IReadOnlyList<int> Positions);

/// <summary>
/// Scores how well typed text fits a name, from 0 to 100. From best to worst: the whole name, its start,
/// the start of a later word, first letters of words ("vsc"), the middle of a word, letters in order, one typo.
/// </summary>
public static class Matcher
{
    private const int MaxLength = 200;

    public static Match? Match(string query, string name)
    {
        var words = Fold(query).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0 || name.Length == 0) return null;
        if (name.Length > MaxLength) name = name[..MaxLength];
        var text = Fold(name);
        var starts = WordStarts(name);

        // The whole text first, so "visual studio" beats the same two words found apart.
        var whole = One(string.Join(' ', words), text, starts);
        if (words.Length == 1 || whole is { Score: > 60 }) return whole;

        var total = 0d;
        var positions = new SortedSet<int>();
        foreach (var word in words)
        {
            if (One(word, text, starts) is not { } match) return whole;
            total += match.Score;
            positions.UnionWith(match.Positions);
        }
        var apart = new Match(total / words.Length * 0.9, [.. positions]);
        return whole is not null && whole.Score > apart.Score ? whole : apart;
    }

    private static Match? One(string query, string text, bool[] starts)
    {
        // Short names win a tie: "Word" before "WordPad".
        var brevity = 5.0 * query.Length / Math.Max(query.Length, text.Length);
        if (text == query) return new Match(100, Range(0, query.Length));
        if (text.StartsWith(query, StringComparison.Ordinal)) return new Match(88 + brevity, Range(0, query.Length));

        for (var at = 1; at + query.Length <= text.Length; at++)
        {
            if (starts[at] && string.CompareOrdinal(text, at, query, 0, query.Length) == 0)
                return new Match(76 + brevity, Range(at, query.Length));
        }

        if (Jump(query, text, starts) is { } jump)
        {
            var jumps = jump.Zip(jump.Skip(1)).Count(pair => pair.Second != pair.First + 1);
            return new Match(Math.Max(58, (jump[0] == 0 ? 72 : 66) - 2 * jumps) + brevity / 5, jump);
        }

        var middle = query.Length > 1 ? text.IndexOf(query, StringComparison.Ordinal) : -1;
        if (middle >= 0 && query.Any(char.IsLetterOrDigit)) return new Match(48 + brevity, Range(middle, query.Length));
        if (InOrder(query, text, starts) is { } order) return new Match(30 + brevity, order);
        return Typo(query, text, starts) is { } typo ? new Match(20 + brevity, typo) : null;
    }

    /// <summary>Each letter either follows the last one or starts a word: "vscode" in Visual Studio Code.</summary>
    private static int[]? Jump(string query, string text, bool[] starts)
    {
        if (query.Length < 2 || query.Length > text.Length) return null;
        var path = new int[query.Length];
        var dead = new HashSet<(int, int)>(); // Without this, repeated letters take exponential time.
        for (var at = 0; at < text.Length; at++)
            if (starts[at] && text[at] == query[0] && Step(1, at)) return path;
        return null;

        bool Step(int letter, int last)
        {
            path[letter - 1] = last;
            if (letter == query.Length) return true;
            if (!dead.Add((letter, last))) return false;
            if (last + 1 < text.Length && text[last + 1] == query[letter] && Step(letter + 1, last + 1)) return true;
            for (var at = last + 1; at < text.Length; at++)
                if (starts[at] && text[at] == query[letter] && Step(letter + 1, at)) return true;
            return false;
        }
    }

    /// <summary>Letters in order with small gaps, from the start of a word: "dscrd" in Discord.</summary>
    private static int[]? InOrder(string query, string text, bool[] starts)
    {
        if (query.Length < 3) return null;
        for (var start = 0; start < text.Length; start++)
        {
            if (!starts[start] || text[start] != query[0]) continue;
            var path = new List<int> { start };
            for (var at = start + 1; at < text.Length && path.Count < query.Length && at - start < query.Length * 2; at++)
                if (text[at] == query[path.Count]) path.Add(at);
            if (path.Count == query.Length) return [.. path];
        }
        return null;
    }

    /// <summary>One wrong, missing, extra or swapped letter at the start of a word: "chorme" in Chrome.</summary>
    private static int[]? Typo(string query, string text, bool[] starts)
    {
        if (query.Length < 4) return null;
        for (var start = 0; start < text.Length; start++)
        {
            if (!starts[start]) continue;
            for (var length = query.Length - 1; length <= query.Length + 1 && start + length <= text.Length; length++)
                if (OneEditApart(query, text.AsSpan(start, length))) return Range(start, length);
        }
        return null;
    }

    private static bool OneEditApart(ReadOnlySpan<char> a, ReadOnlySpan<char> b)
    {
        var same = a.CommonPrefixLength(b);
        a = a[same..];
        b = b[same..];
        if (a.Length == b.Length)
            return a.Length > 0 && (a[1..].SequenceEqual(b[1..])
                || a.Length > 1 && a[0] == b[1] && a[1] == b[0] && a[2..].SequenceEqual(b[2..]));
        return a.Length > b.Length ? a[1..].SequenceEqual(b) : b[1..].SequenceEqual(a);
    }

    /// <summary>Lower case without accents. Keeps the length, so positions still fit the original.</summary>
    private static string Fold(string text) => string.Create(text.Length, text, (span, source) =>
    {
        for (var i = 0; i < span.Length; i++)
        {
            var c = source[i];
            if (c > 127 && !char.IsSurrogate(c)) c = c.ToString().Normalize(NormalizationForm.FormD)[0];
            span[i] = char.IsWhiteSpace(c) ? ' ' : char.ToLower(c, CultureInfo.InvariantCulture);
        }
    });

    private static bool[] WordStarts(string name)
    {
        var starts = new bool[name.Length];
        for (var i = 0; i < name.Length; i++)
        {
            var c = name[i];
            if (!char.IsLetterOrDigit(c)) continue;
            // "vs22" should find Visual Studio 2022.
            if (i >= 2 && char.IsDigit(c) && char.IsDigit(name[i - 1]) && char.IsDigit(name[i - 2])
                && i + 2 == name.Length && char.IsDigit(name[i + 1])) starts[i] = true;
            else starts[i] = i == 0 || !char.IsLetterOrDigit(name[i - 1])
                || char.IsUpper(c) && char.IsLower(name[i - 1])
                || char.IsDigit(c) && !char.IsDigit(name[i - 1])
                || char.IsLetter(c) && char.IsDigit(name[i - 1]);
        }
        return starts;
    }

    private static int[] Range(int start, int count) => [.. Enumerable.Range(start, count)];
}
