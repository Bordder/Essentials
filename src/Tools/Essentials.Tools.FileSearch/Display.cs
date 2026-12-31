using System.Globalization;

namespace Essentials.Tools.FileSearch;

internal static class Display
{
    public static string Size(long bytes)
    {
        string[] units = ["bytes", "KB", "MB", "GB", "TB"];
        double value = bytes;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1) { value /= 1024; unit++; }
        if (unit == 0) return bytes == 1 ? "1 byte" : $"{bytes} bytes";
        return $"{value.ToString(value < 9.95 ? "0.0" : "0", CultureInfo.CurrentCulture)} {units[unit]}";
    }

    public static string Date(DateTime? time)
    {
        if (time is not { } t) return "";
        var today = DateTime.Today;
        if (t.Date == today) return $"Today {t:t}";
        if (t.Date == today.AddDays(-1)) return $"Yesterday {t:t}";
        return t.ToString("d", CultureInfo.CurrentCulture);
    }

    public static string Count(int count, string one, string many) => count == 1 ? $"1 {one}" : $"{count.ToString("N0", CultureInfo.CurrentCulture)} {many}";
}
