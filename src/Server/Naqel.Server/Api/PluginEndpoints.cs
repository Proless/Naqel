using Naqel.Contracts;

namespace Naqel.Server.Api;

/// <summary>
/// <see cref="IPluginOperations"/> under <c>/plugins</c>.
/// </summary>
internal static class PluginEndpoints
{
    public static void MapPlugins(this IEndpointRouteBuilder api)
    {
        var plugins = api.MapGroup("/plugins").WithTags("Plugins");

        plugins.MapGet("/", (INaqel naqel, CancellationToken cancellationToken) => naqel.Plugins.ListAsync(cancellationToken))
            .WithName("ListPlugins").WithSummary("The plugins loaded, failed and waiting for a restart.");

        plugins.MapGet("/catalog", (INaqel naqel, CancellationToken cancellationToken, string query = "") => naqel.Plugins.SearchAsync(query, cancellationToken))
            .WithName("SearchPlugins").WithSummary("Searches the catalog's sources for plugins.");

        plugins.MapPost("/{pluginId}/install", (string pluginId, INaqel naqel, CancellationToken cancellationToken, string? version = null) =>
            Endpoints.Done(naqel.Plugins.InstallAsync(pluginId, version, cancellationToken)))
            .WithName("InstallPlugin").WithSummary("Installs or updates a plugin from the catalog on the next start, the newest version unless one is given.");

        plugins.MapDelete("/{pluginId}", (string pluginId, INaqel naqel, CancellationToken cancellationToken) =>
            Endpoints.Done(naqel.Plugins.RemoveAsync(pluginId, cancellationToken)))
            .WithName("RemovePlugin").WithSummary("Removes a plugin.");

        plugins.MapGet("/{pluginId}/settings", (string pluginId, INaqel naqel, CancellationToken cancellationToken) => naqel.Plugins.GetSettingsAsync(pluginId, cancellationToken))
            .WithName("GetPluginSettings").WithSummary("A plugin's settings with their values; secret values aren't returned.");

        plugins.MapPut("/{pluginId}/settings/{key}", (string pluginId, string key, SettingRequest setting, INaqel naqel, CancellationToken cancellationToken) =>
            Endpoints.Done(naqel.Plugins.SetSettingAsync(pluginId, key, setting.Value, cancellationToken)))
            .WithName("SetPluginSetting").WithSummary("Sets one of a plugin's settings; a null value returns it to its default.");
    }
}

/// <summary>
/// A setting's new value.
/// </summary>
/// <param name="Value">The value, or <c>null</c> for the setting's default</param>
internal sealed record SettingRequest(string? Value);
