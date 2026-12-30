namespace Naqel.Plugins;

/// <summary>
/// The entries the user added to the plugin's lists, of the kinds it registered with
/// <see cref="IPluginRegistry.AddEntryKind"/>, as they are at each moment.
/// </summary>
public interface IPluginEntries
{
    /// <summary>
    /// Raised with the kind whose entries changed: one added, changed or removed.
    /// </summary>
    event Action<string>? Changed;

    /// <summary>
    /// The entries of a kind, in the order the user added them.
    /// </summary>
    IReadOnlyList<PluginEntry> OfKind(string kind);
}
