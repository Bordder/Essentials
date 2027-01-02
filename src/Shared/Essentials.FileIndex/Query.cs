using System.Globalization;
using System.IO.Enumeration;
using System.Text;

namespace Essentials.FileIndex;

public readonly record struct Highlight(int Start, int Length);

/// <summary>Builds paths for one thread. Files in one folder usually follow each other, so the folder is kept.</summary>
internal sealed class PathBuffer
{
    private readonly char[] _buffer = new char[33_000]; // longer than the longest path that Windows allows
    private int _folder = -1;
    private int _folderLength;

    public ReadOnlySpan<char> PathOf(VolumeIndex index, int entry)
    {
        var folder = index.Parent(entry);
        if (folder != _folder)
        {
            _folderLength = index.WritePath(folder, _buffer);
            if (_folderLength > 0 && folder != 0 && _folderLength < _buffer.Length) _buffer[_folderLength++] = Path.DirectorySeparatorChar;
            _folder = folder;
        }
        var name = index.Name(entry);
        if (_folderLength < 0 || _folderLength + name.Length > _buffer.Length) return name;
        name.CopyTo(_buffer.AsSpan(_folderLength));
        return _buffer.AsSpan(0, _folderLength + name.Length);
    }
}

/// <summary>
/// What the person typed, understood once and then checked against every name.
/// Words must all match. A word that is not in the name may be in the path, as long as one word is in the name.
/// </summary>
public sealed class Query
{
    private readonly List<Term> _terms = [];
    private readonly List<Term> _exclusions = [];
    private readonly List<FileType> _extensions = [];
    private readonly List<string> _words = [];
    private int _plainTerms;
    private bool? _folders;
    private long _minSize = long.MinValue, _maxSize = long.MaxValue;
    private uint _from, _to = uint.MaxValue;
    private bool _hasDates;

    /// <summary>A filter that made no sense, in words for the person. The rest of the search still runs.</summary>
    public string? Problem { get; private set; }

    /// <summary>The first plain word, which decides how well a name matches.</summary>
    internal string? MainWord => _words.Count == 0 ? null : _words[0];

    public static Query Parse(string text, DateTime now)
    {
        var query = new Query();
        foreach (var (token, quoted) in Tokens(text)) query.Read(token, quoted, now);
        return query;
    }

    // ---- Matching ----

    internal enum Match { No, InName, ThroughPath }

    /// <summary>Checks one entry. The buffer builds the path when a word needs it.</summary>
    internal Match Check(VolumeIndex index, int entry, PathBuffer buffer)
    {
        var flags = index.Flags(entry);
        var isFolder = (flags & EntryFlags.Folder) != 0; // HasFlag makes garbage until .NET has optimized this, 70 MB per search of a full drive
        if (_folders is { } wanted && wanted != isFolder) return Match.No;
        var name = index.Name(entry);

        // Names first, because that is what rules out nearly everything.
        var missing = false;
        var inName = 0;
        foreach (var term in _terms)
        {
            if (!term.NeedsPath && term.IsIn(name)) inName++;
            else if (term.MayBeInPath || term.NeedsPath) missing = true;
            else return Match.No;
        }
        if (missing && _plainTerms > 0 && inName == 0) return Match.No;

        foreach (var extension in _extensions)
            if (!extension.Matches(name, isFolder)) return Match.No;
        if (_minSize != long.MinValue || _maxSize != long.MaxValue)
            if (index.Size(entry) < _minSize || index.Size(entry) > _maxSize) return Match.No;
        if (_hasDates)
        {
            var modified = index.Modified(entry);
            if (modified == 0 || modified < _from || modified > _to) return Match.No;
        }

        var path = ReadOnlySpan<char>.Empty;
        foreach (var term in _exclusions)
            if (term.NeedsPath ? term.IsIn(Path(ref path)) : term.IsIn(name)) return Match.No;
        if (!missing) return Match.InName;

        foreach (var term in _terms)
        {
            if (term.NeedsPath ? term.IsIn(Path(ref path)) : term.IsIn(name)) continue;
            // Without the drive, or "report d" would find every report on D:.
            if (term.NeedsPath || !term.IsIn(Path(ref path)[Math.Min(index.Root.Length, path.Length)..])) return Match.No;
        }
        return _plainTerms == inName ? Match.InName : Match.ThroughPath;

        ReadOnlySpan<char> Path(ref ReadOnlySpan<char> path)
        {
            if (path.IsEmpty) path = buffer.PathOf(index, entry);
            return path;
        }
    }

    /// <summary>The parts of a name to show in bold, in order and without overlaps.</summary>
    public IReadOnlyList<Highlight> Highlights(string name)
    {
        var marked = new bool[name.Length];
        foreach (var word in _words)
            for (var at = name.IndexOf(word, StringComparison.OrdinalIgnoreCase); at >= 0; at = name.IndexOf(word, at + 1, StringComparison.OrdinalIgnoreCase))
                Array.Fill(marked, true, at, word.Length);

        var result = new List<Highlight>();
        for (var i = 0; i < marked.Length; i++)
        {
            if (!marked[i]) continue;
            var start = i;
            while (i < marked.Length && marked[i]) i++;
            result.Add(new Highlight(start, i - start));
        }
        return result;
    }

    // ---- Reading what was typed ----

    private static IEnumerable<(string Token, bool Quoted)> Tokens(string text)
    {
        var token = new StringBuilder();
        var inQuotes = false;
        var quoted = false;
        foreach (var c in text)
        {
            if (c == '"') { inQuotes = !inQuotes; quoted = true; }
            else if (char.IsWhiteSpace(c) && !inQuotes)
            {
                if (token.Length > 0) yield return (token.ToString(), quoted);
                token.Clear();
                quoted = false;
            }
            else token.Append(c);
        }
        if (token.Length > 0) yield return (token.ToString(), quoted);
    }

    private void Read(string token, bool quoted, DateTime now)
    {
        var colon = token.IndexOf(':');
        if (colon > 1 && ReadFilter(token[..colon].ToLowerInvariant(), token[(colon + 1)..], now)) return;

        // "-" alone is somebody about to type an exclusion.
        var exclude = !quoted && token[0] is '-' or '!';
        if (exclude) token = token[1..];
        if (token.Length == 0) return;

        var term = new Term(quoted ? [token] : token.Split('|', StringSplitOptions.RemoveEmptyEntries));
        if (term.IsEmpty) return;
        (exclude ? _exclusions : _terms).Add(term);
        if (exclude) return;
        if (!term.NeedsPath) _plainTerms++;
        _words.AddRange(term.Words);
    }

    private bool ReadFilter(string name, string value, DateTime now)
    {
        switch (name)
        {
            case "ext" or "type":
                var extensions = value.Split([';', ',', '|'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Select(e => e.TrimStart('*').TrimStart('.')).Where(e => e.Length > 0).ToArray();
                if (extensions.Length > 0) _extensions.Add(new FileType("", false, extensions));
                return true;
            case "folder" or "folders" or "file" or "files":
                _folders = name.StartsWith("folder");
                if (value.Length > 0) Read(value, false, now);
                return true;
            case "size":
                if (value.Trim('<', '>', '=', '.').Length == 0) return true;
                if (Range(value, ParseSize) is { } size) (_minSize, _maxSize) = size;
                else Problem = $"\"{value}\" is not a size. Try size:>10mb.";
                return true;
            case "date" or "modified" or "dm":
                if (value.Trim('<', '>', '=', '.').Length == 0) return true;
                if (Range(value, v => ParseDate(v, now)) is { } date)
                {
                    _hasDates = true;
                    _from = (uint)Math.Clamp(date.From, 0, uint.MaxValue);
                    _to = (uint)Math.Clamp(date.To, 0, uint.MaxValue);
                }
                else Problem = $"\"{value}\" is not a date. Try date:today or date:>2026-01-31.";
                return true;
            default:
                return false;
        }
    }

    /// <summary>Reads "x", "&gt;x", "&gt;=x", "&lt;x", "&lt;=x" and "x..y". A value covers a span, such as a whole day.</summary>
    private static (long From, long To)? Range(string text, Func<string, (long From, long To)?> parse)
    {
        var dots = text.IndexOf("..", StringComparison.Ordinal);
        if (dots >= 0)
        {
            var from = text[..dots];
            var to = text[(dots + 2)..];
            var low = from.Length == 0 ? (long.MinValue, 0) : parse(from);
            var high = to.Length == 0 ? (0, long.MaxValue) : parse(to);
            return low is null || high is null ? null : (low.Value.Item1, high.Value.Item2);
        }
        var sign = text.TakeWhile(c => c is '<' or '>' or '=').Count();
        if (parse(text[sign..]) is not { } value) return null;
        return text[..sign] switch
        {
            ">" => (value.To + 1, long.MaxValue),
            ">=" => (value.From, long.MaxValue),
            "<" => (long.MinValue, value.From - 1),
            "<=" => (long.MinValue, value.To),
            _ => value,
        };
    }

    private static (long, long)? ParseSize(string text)
    {
        var digits = text.TakeWhile(c => char.IsAsciiDigit(c) || c == '.').Count();
        if (!double.TryParse(text[..digits], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number)) return null;
        double unit = text[digits..].ToLowerInvariant() switch
        {
            "" or "b" => 1,
            "k" or "kb" => 1L << 10,
            "m" or "mb" => 1L << 20,
            "g" or "gb" => 1L << 30,
            "t" or "tb" => 1L << 40,
            _ => 0,
        };
        if (unit == 0 || number * unit > long.MaxValue / 2) return null;
        var bytes = (long)(number * unit);
        return (bytes, bytes);
    }

    private static (long, long)? ParseDate(string text, DateTime now)
    {
        var today = now.Date;
        (DateTime From, DateTime Until)? span = text.ToLowerInvariant() switch
        {
            "today" => (today, today.AddDays(1)),
            "yesterday" => (today.AddDays(-1), today),
            "week" => (today.AddDays(-6), today.AddDays(1)),
            "month" => (today.AddDays(-30), today.AddDays(1)),
            "year" => (today.AddDays(-365), today.AddDays(1)),
            _ => null,
        };
        if (span is null)
        {
            if (Exact("yyyy-M-d") is { } day) span = (day, day.AddDays(1));
            else if (Exact("yyyy-M") is { } month) span = (month, month.AddMonths(1));
            else if (Exact("yyyy") is { Year: < 9999 } year) span = (year, year.AddYears(1));
            else return null;
        }
        return (Seconds(span.Value.From), Seconds(span.Value.Until) - 1);

        DateTime? Exact(string format) =>
            DateTime.TryParseExact(text, format, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var date) && date.Year < 9999 ? date : null;
        static long Seconds(DateTime time) => (time.ToUniversalTime() - DateTime.UnixEpoch).Ticks / TimeSpan.TicksPerSecond;
    }

    /// <summary>One word, or several with | between them where any will do.</summary>
    private sealed class Term
    {
        private readonly (string Text, bool Wild)[] _choices;

        public Term(string[] choices)
        {
            NeedsPath = choices.Any(c => c.Contains('\\') || c.Contains('/') || c is [_, ':']);
            _choices = [.. choices.Select(Prepare)];
            Words = NeedsPath ? [] : [.. _choices.Where(c => !c.Wild).Select(c => c.Text)];
            MayBeInPath = !NeedsPath && _choices.Any(c => !c.Wild); // kept, because it is asked for every file
        }

        public bool IsEmpty => _choices.Length == 0;

        /// <summary>The word has a slash or is a drive, so it can only match a full path.</summary>
        public bool NeedsPath { get; }
        public bool MayBeInPath { get; }
        public string[] Words { get; }

        public bool IsIn(ReadOnlySpan<char> text)
        {
            foreach (var (choice, wild) in _choices)
                if (wild ? FileSystemName.MatchesSimpleExpression(choice, text) : text.Contains(choice, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        private (string, bool) Prepare(string choice)
        {
            if (NeedsPath) choice = choice.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar);
            if (!choice.Contains('*') && !choice.Contains('?')) return (choice, false);
            if (NeedsPath && choice is not [_, ':', ..]) choice = "*" + choice;
            return (choice.Replace("\\", "\\\\"), true); // the matcher treats \ as an escape
        }
    }
}
