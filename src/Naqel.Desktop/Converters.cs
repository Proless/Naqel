using Avalonia.Data.Converters;
using Avalonia.Media.Imaging;
using Naqel.Contracts;

namespace Naqel.Desktop;

/// <summary>
/// What the views show of the contracts' data that the view models don't say themselves.
/// </summary>
internal static class Converters
{
    /// <summary>A plugin's status, with what happens to it on the next start.</summary>
    public static readonly IValueConverter PluginStatus = new FuncValueConverter<PluginInfo?, string>(plugin => plugin switch
    {
        null => "",
        { PendingRemoval: true } => "Removed when Naqel starts next",
        { Status: Contracts.PluginStatus.Pending } => $"Installed when Naqel starts next ({plugin.PendingVersion})",
        { PendingVersion: { } next } => $"Updated to {next} when Naqel starts next",
        { Status: Contracts.PluginStatus.Failed } => $"Didn't load: {plugin.Problem}",
        _ => "Loaded"
    });

    /// <summary>Where a location is, or why it can't be used.</summary>
    public static readonly IValueConverter LocationStatus = new FuncValueConverter<LocationInfo?, string>(location => location switch
    {
        null => "",
        { Available: false } => location.Problem ?? "Not available",
        _ => location.Settings.TryGetValue("path", out var path) ? path : location.Kind
    });

    /// <summary>An image a question shows, such as a captcha.</summary>
    public static readonly IValueConverter Image = new FuncValueConverter<ReadOnlyMemory<byte>, Bitmap?>(bytes =>
    {
        if (bytes.IsEmpty)
        {
            return null;
        }
        using var stream = new MemoryStream(bytes.ToArray());
        return new Bitmap(stream);
    });
}
