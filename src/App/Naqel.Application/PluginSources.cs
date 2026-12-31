using System.Diagnostics;
using Naqel.Contracts;
using Naqel.Manager;

namespace Naqel.Application;

/// <summary>
/// Where plugins come from: the sources the user turned on, and the catalog that searches them all.
/// </summary>
/// <param name="pluginsDirectory">Where plugins are installed</param>
/// <param name="included">The folder with the plugins that came with the app, or <c>null</c></param>
/// <param name="settings">Says the user's sources, and keeps what's been installed from whom</param>
internal sealed class PluginSources(string pluginsDirectory, string? included, AppSettingsStore settings)
{
    private readonly Lock _lock = new();
    private List<string> _searched = [];
    private PluginCatalog? _catalog;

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
                    _catalog = new PluginCatalog(pluginsDirectory, searched, included);
                }
                return _catalog;
            }
        }
    }

    /// <summary>
    /// Installs the plugins that came with the app, and updates them as the app is; one the user removes stays removed.
    /// </summary>
    public async Task InstallIncludedAsync(CancellationToken cancellationToken)
    {
        // What was removed is kept while an app without any is used
        if (included == null)
        {
            return;
        }
        var before = await settings.LoadIncludedPluginsAsync(cancellationToken).ConfigureAwait(false);
        var installed = await Catalog.InstallIncludedAsync(before, cancellationToken).ConfigureAwait(false);
        await settings.SaveIncludedPluginsAsync(before.Union(installed.Done, StringComparer.OrdinalIgnoreCase), cancellationToken).ConfigureAwait(false);
        Warn(installed);
    }

    /// <summary>
    /// Installs the plugins the host names, each once, so one the user removes stays removed for as long as it's named; staged,
    /// so they load with the others. What can't be installed is said, and tried again on the next start.
    /// </summary>
    public async Task InstallNamedAsync(IReadOnlyList<string> ids, CancellationToken cancellationToken)
    {
        var before = await settings.LoadNamedPluginsAsync(cancellationToken).ConfigureAwait(false);
        if (ids.Count == 0 && before.Count == 0)
        {
            return;
        }
        var named = await Catalog.InstallNamedAsync(ids, before, cancellationToken).ConfigureAwait(false);
        await settings.SaveNamedPluginsAsync(named.Done, cancellationToken).ConfigureAwait(false);
        await AddPublishersAsync(named.Installed.SelectMany(package => package.Publishers), cancellationToken).ConfigureAwait(false);
        Warn(named);
    }

    private static void Warn(NamedPlugins plugins)
    {
        foreach (var (id, problem) in plugins.Problems)
        {
            Trace.TraceWarning($"The plugin {id} couldn't be installed, which the next start tries again: {problem.Message}");
        }
    }

    /// <summary>Keeps who a plugin was installed from, whom the user isn't asked about again.</summary>
    public async Task AddPublishersAsync(IEnumerable<string> publishers, CancellationToken cancellationToken)
    {
        var known = await settings.LoadPluginPublishersAsync(cancellationToken).ConfigureAwait(false);
        var all = known.Concat(publishers).ToHashSet(StringComparer.Ordinal);
        if (all.Count > known.Count)
        {
            await settings.SavePluginPublishersAsync(all, cancellationToken).ConfigureAwait(false);
        }
    }
}
