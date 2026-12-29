namespace Naqel.Plugins;

/// <summary>
/// A plugin's settings, which the UIs show and the plugin reads through <see cref="IPluginContext.Settings"/>.
/// </summary>
/// <param name="Settings">The settings, in the order they're shown</param>
public sealed record SettingSet(IReadOnlyList<SettingDefinition> Settings)
{
    /// <summary>
    /// Checks the settings' values together, by key, as they would be with their defaults, whenever the user saves some, before
    /// any is kept. It throws an <see cref="ArgumentException"/> that says, in Naqel's language, what's wrong, such as a URL
    /// that isn't one. <c>null</c> for no check beyond the settings' own.
    /// </summary>
    public Action<IReadOnlyDictionary<string, string>>? Check { get; init; }
}
