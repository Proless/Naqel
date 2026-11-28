using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Naqel.Contracts;
using Naqel.Plugins;
using Naqel.Presentation;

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

    /// <summary>The icon of an entry in the side bar, by the name the view model gives it, as one of Semi's.</summary>
    public static readonly IValueConverter NavigationIcon = new FuncValueConverter<string?, Geometry?>(name =>
    {
        var key = name switch
        {
            "downloads" => "SemiIconDownload",
            "all" => "SemiIconList",
            "active" => "SemiIconPlayCircle",
            "completed" => "SemiIconTickCircle",
            "failed" => "SemiIconAlertCircle",
            "manage" => "SemiIconAppCenter",
            "locations" => "SemiIconFolder",
            "plugins" => "SemiIconPuzzle",
            "accounts" => "SemiIconUser",
            "settings" => "SemiIconSetting",
            _ => null
        };
        return key is not null && Avalonia.Application.Current is { } app && app.TryFindResource(key, out var icon) ? icon as Geometry : null;
    });

    /// <summary>What the button that folds the side bar does, by whether it's folded.</summary>
    public static readonly IValueConverter FoldTip = new FuncValueConverter<bool?, string>(folded =>
        folded == true ? "Expand the side bar" : "Collapse the side bar to its icons");

    /// <summary>
    /// Whether a job's state is one of those the parameter names, separated by commas, to color it by what it means.
    /// </summary>
    public static readonly IValueConverter StateIs = new FuncValueConverter<JobState, string, bool>((state, names) =>
        names is not null && names.Split(',').Contains(state.ToString(), StringComparer.Ordinal));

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
