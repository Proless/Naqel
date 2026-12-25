using System.Diagnostics;
using Naqel.Contracts;
using Naqel.Manager;

namespace Naqel.Application;

/// <summary>
/// Where plugins come from: the folder of those that come with Naqel, which is searched first, so a removed one can be
/// installed again without the network, then the sources the user turned on; and the catalog that searches them all.
/// </summary>
/// <param name="pluginsDirectory">Where plugins are installed</param>
/// <param name="bundled">The folder of plugins that come with Naqel, or <c>null</c> without one</param>
/// <param name="settings">Says the user's sources, and keeps which plugins Naqel has offered already</param>
internal sealed class PluginSources(string pluginsDirectory, string? bundled, AppSettingsStore settings)
{
    private readonly Lock _lock = new();
    private List<string> _searched = [];
    private PluginCatalog? _catalog;

    /// <summary>The folder of plugins that come with Naqel, as a source, or <c>null</c> without one.</summary>
    public PluginSource? Bundled => bundled != null && Directory.Exists(bundled) ? new PluginSource("Naqel", Path.GetFullPath(bundled)) { BuiltIn = true } : null;

    /// <summary>The catalog of the sources as they are now.</summary>
    public PluginCatalog Catalog
    {
        get
        {
            List<string> searched = [.. settings.Current.PluginSources.Where(source => source.Enabled).Select(source => source.Address)];
            lock (_lock)
            {
                if (_catalog == null || !_searched.SequenceEqual(searched, StringComparer.Ordinal))
                {
                    _searched = searched;
                    _catalog = new PluginCatalog(pluginsDirectory, Bundled is { } own ? [own.Address, .. searched] : searched);
                }
                return _catalog;
            }
        }
    }

    /// <summary>
    /// Installs each plugin that comes with Naqel, once, and newer versions of them; staged, so they load with the others.
    /// </summary>
    public async Task InstallBundledAsync(CancellationToken cancellationToken)
    {
        if (bundled == null || !Directory.Exists(bundled))
        {
            return;
        }
        var offered = await settings.LoadBundledPluginsAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await settings.SaveBundledPluginsAsync(await Catalog.InstallBundledAsync(bundled, offered, cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // Naqel starts without them rather than not at all; the catalog can install them
        catch (Exception ex) when (ex is not OperationCanceledException)
#pragma warning restore CA1031
        {
            Trace.TraceWarning($"The plugins that come with Naqel couldn't be installed: {ex.Message}");
        }
    }
}
