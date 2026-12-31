using Naqel.Plugins;

namespace PLUGIN_NAMESPACE;

/// <summary>
/// What Naqel loads: it registers the plugin's setting and its resolver.
/// </summary>
public sealed class Plugin : INaqelPlugin
{
    internal const string RepositoriesSetting = "repositories";

    public void Register(IPluginRegistry registry, IPluginContext context)
    {
        registry.AddSettings(new SettingSet(
        [
            new SettingDefinition(RepositoriesSetting, "Repositories as ZIP files", SettingKind.Boolean)
            {
                Description = "A link to a repository transfers it as a ZIP file.",
                Default = "true"
            }
        ]));
        registry.AddResolver(new TransferResolver { Sources = new GitHubResolver(context.Settings, context.Localizer) });
    }
}
