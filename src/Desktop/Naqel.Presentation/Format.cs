using System.Globalization;

namespace Naqel.Presentation;

/// <summary>
/// Sizes, speeds and times as the UI shows them.
/// </summary>
public static class Format
{
    private static readonly string[] Units = ["B", "KB", "MB", "GB", "TB"];

    /// <summary>A size, such as 1.5 MB, in decimal units of 1000, as the web UI shows it.</summary>
    public static string Bytes(long bytes)
    {
        double value = bytes;
        var unit = 0;
        while (Math.Abs(value) >= 1000 && unit < Units.Length - 1)
        {
            value /= 1000;
            unit++;
        }
        return unit == 0
            ? string.Create(CultureInfo.CurrentCulture, $"{bytes} B")
            : string.Create(CultureInfo.CurrentCulture, $"{value:0.#} {Units[unit]}");
    }

    /// <summary>A speed, such as 2.3 MB/s, or empty when nothing moves.</summary>
    public static string Rate(double bytesPerSecond) => bytesPerSecond <= 0 ? "" : Bytes((long)bytesPerSecond) + "/s";

    /// <summary>How long is left, such as 3 min 20 s, or empty when it can't be told.</summary>
    public static string Remaining(long transferred, long? total, double bytesPerSecond)
    {
        if (total is not long length || bytesPerSecond <= 0 || transferred >= length)
        {
            return "";
        }
        var left = TimeSpan.FromSeconds((length - transferred) / bytesPerSecond);
        return left.TotalHours >= 1
            ? string.Create(CultureInfo.CurrentCulture, $"{(int)left.TotalHours} h {left.Minutes} min")
            : left.TotalMinutes >= 1
                ? string.Create(CultureInfo.CurrentCulture, $"{left.Minutes} min {left.Seconds} s")
                : string.Create(CultureInfo.CurrentCulture, $"{Math.Max(1, left.Seconds)} s");
    }

    /// <summary>How much of a whole moved, from 0 to 1, or 0 while the whole isn't known.</summary>
    public static double Fraction(long transferred, long? total) =>
        total is > 0 ? Math.Min(1, (double)transferred / total.Value) : 0;
}
