using System.Globalization;

namespace Naqel.Server;

/// <summary>
/// Sizes as people write them in a configuration: <c>500GB</c>, <c>1.5 TB</c>, or only the number of bytes. A unit is a
/// thousand of the one before it, as in the web UI, and as disks are sold; with an <c>i</c>, as in <c>GiB</c>, it's 1,024.
/// </summary>
internal static class ByteSize
{
    private static readonly string[] s_units = ["", "K", "M", "G", "T", "P"];

    public static bool TryParse(string text, out long bytes)
    {
        bytes = 0;
        var trimmed = text.AsSpan().Trim();
        var end = trimmed.LastIndexOfAnyInRange('0', '9') + 1;
        if (!decimal.TryParse(trimmed[..end], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number))
        {
            return false;
        }
        var unit = trimmed[end..].Trim().ToString().ToUpperInvariant();
        unit = unit.EndsWith('B') ? unit[..^1] : unit;
        var step = unit.EndsWith('I') ? 1024m : 1000m;
        var power = Array.IndexOf(s_units, step == 1024m ? unit[..^1] : unit);
        // "i" alone isn't a unit
        if (power < 0 || step == 1024m && power == 0)
        {
            return false;
        }
        for (var i = 0; i < power; i++)
        {
            number *= step;
            if (number > long.MaxValue)
            {
                return false;
            }
        }
        if (number > long.MaxValue)
        {
            return false;
        }
        bytes = (long)number;
        return true;
    }
}
