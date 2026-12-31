using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;

namespace Essentials.Core.Updates;

/// <summary>
/// A version such as 1.0.0-beta4. Numbers inside the last part count as numbers, so beta10 is newer
/// than beta9. Plain semantic versioning would sort those the other way round.
/// </summary>
public sealed partial class AppVersion : IComparable<AppVersion>
{
    private readonly int[] _numbers;
    private readonly string _pre;

    private AppVersion(string text, int[] numbers, string pre) => (Text, _numbers, _pre) = (text, numbers, pre);

    /// <summary>As it appears in file names: 1.0.0-beta4.</summary>
    public string Text { get; }
    public bool IsTest => _pre.Length > 0;

    /// <summary>For people: 1.0.0 beta 4.</summary>
    public override string ToString() => IsTest ? $"{string.Join('.', _numbers)} {string.Join(' ', Parts(_pre))}" : Text;

    public static bool TryParse(string? text, [NotNullWhen(true)] out AppVersion? version)
    {
        version = null;
        // Build information after a plus sign says nothing about which version is newer.
        var match = Pattern().Match(text?.Split('+')[0] ?? "");
        if (!match.Success) return false;
        version = new AppVersion(match.Value, [.. Enumerable.Range(1, 3).Select(i => int.Parse(match.Groups[i].Value))], match.Groups[4].Value);
        return true;
    }

    public int CompareTo(AppVersion? other)
    {
        if (other is null) return 1;
        for (var i = 0; i < 3; i++)
            if (_numbers[i].CompareTo(other._numbers[i]) is not 0 and var order) return order;
        // The finished version comes after its betas.
        if (IsTest != other.IsTest) return IsTest ? -1 : 1;

        var (mine, theirs) = (Parts(_pre), Parts(other._pre));
        for (var i = 0; i < Math.Min(mine.Length, theirs.Length); i++)
            if (ComparePart(mine[i], theirs[i]) is not 0 and var order) return order;
        return mine.Length.CompareTo(theirs.Length);
    }

    private static int ComparePart(string a, string b)
    {
        if (!char.IsAsciiDigit(a[0]) || !char.IsAsciiDigit(b[0])) return string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
        (a, b) = (a.TrimStart('0'), b.TrimStart('0'));
        return a.Length != b.Length ? a.Length.CompareTo(b.Length) : string.CompareOrdinal(a, b);
    }

    private static string[] Parts(string pre) => [.. PartPattern().Matches(pre).Select(m => m.Value)];

    [GeneratedRegex(@"^([0-9]{1,6})\.([0-9]{1,6})\.([0-9]{1,6})(?:-([0-9A-Za-z][0-9A-Za-z.-]{0,40}))?\z")]
    private static partial Regex Pattern();

    [GeneratedRegex("[0-9]+|[A-Za-z]+")]
    private static partial Regex PartPattern();
}
