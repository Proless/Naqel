using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Naqel.Contracts;
using Naqel.Plugins;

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
            .WithName("ListPlugins").WithSummary("The plugins loaded, turned off, failed and waiting for a restart.");

        plugins.MapGet("/sources", (INaqel naqel, CancellationToken cancellationToken) => naqel.Plugins.ListSourcesAsync(cancellationToken))
            .WithName("ListPluginSources").WithSummary("The sources the catalog searches, in order: the plugins that come with Naqel first, then the settings' own, those turned off included.");

        plugins.MapGet("/catalog", (INaqel naqel, CancellationToken cancellationToken, string query = "") => naqel.Plugins.SearchAsync(query, cancellationToken))
            .WithName("SearchPlugins").WithSummary("Searches the catalog's sources for plugins.");

        plugins.MapGet("/updates", (INaqel naqel, CancellationToken cancellationToken) => naqel.Plugins.GetUpdatesAsync(cancellationToken))
            .WithName("GetPluginUpdates").WithSummary("For each plugin installed, its newest version built for this Naqel, where that's newer than the one installed.");

        plugins.MapGet("/translations/{language}", (string language, INaqel naqel, CancellationToken cancellationToken) => naqel.Plugins.GetTranslationsAsync(language, cancellationToken))
            .WithName("GetPluginTranslations").WithSummary("The loaded plugins' translations into a language, by plugin id, each catalog's messages by key; a plugin without one isn't there.");

        plugins.MapPost("/{pluginId}/install", (string pluginId, INaqel naqel, CancellationToken cancellationToken, string? version = null, string? source = null) =>
            Endpoints.Done(naqel.Plugins.InstallAsync(pluginId, version, source, cancellationToken)))
            .WithName("InstallPlugin").WithSummary("Installs or updates a plugin from the catalog and loads it, the newest version from the first source that has it unless they're given; refused while running jobs use it.");

        plugins.MapPost("/install", (Stream content, INaqel naqel, CancellationToken cancellationToken) => naqel.Plugins.InstallFileAsync(content, cancellationToken))
            .Accepts<Stream>("application/octet-stream", "*/*").WithMetadata(new DisableRequestSizeLimitAttribute())
            .WithName("InstallPluginFile").WithSummary("Installs a plugin from its NuGet package or a ZIP file of its folder and loads it, in place of one with the same id; refused while running jobs use that.");

        plugins.MapDelete("/{pluginId}", (string pluginId, INaqel naqel, CancellationToken cancellationToken) =>
            Endpoints.Done(naqel.Plugins.RemoveAsync(pluginId, cancellationToken)))
            .WithName("RemovePlugin").WithSummary("Unloads and removes a plugin; refused while running jobs use it.");

        plugins.MapPost("/{pluginId}/enable", (string pluginId, INaqel naqel, CancellationToken cancellationToken) =>
            Endpoints.Done(naqel.Plugins.EnableAsync(pluginId, cancellationToken)))
            .WithName("EnablePlugin").WithSummary("Turns a plugin that's turned off on again, and loads it.");

        plugins.MapPost("/{pluginId}/disable", (string pluginId, INaqel naqel, CancellationToken cancellationToken) =>
            Endpoints.Done(naqel.Plugins.DisableAsync(pluginId, cancellationToken)))
            .WithName("DisablePlugin").WithSummary("Turns a plugin off: unloaded, but kept installed with its settings; refused while running jobs use it.");

        plugins.MapGet("/{pluginId}/settings", (string pluginId, INaqel naqel, CancellationToken cancellationToken) => naqel.Plugins.GetSettingsAsync(pluginId, cancellationToken))
            .WithName("GetPluginSettings").WithSummary("A plugin's settings with their values; secret values aren't returned.");

        plugins.MapPut("/{pluginId}/settings", (string pluginId, Dictionary<string, string?> values, INaqel naqel, CancellationToken cancellationToken) =>
            Endpoints.Done(naqel.Plugins.SetSettingsAsync(pluginId, values, cancellationToken)))
            .WithName("SetPluginSettings").WithSummary("Changes some of a plugin's settings together, by key; a null value returns one to its default, and those not given stay as they are. The plugin checks them all before any is kept.");

        plugins.MapPost("/{pluginId}/actions/{action}", (string pluginId, string action, RunPluginActionRequest request, INaqel naqel, CancellationToken cancellationToken) =>
            naqel.Plugins.RunActionAsync(pluginId, action, request, cancellationToken))
            .WithName("RunPluginAction").WithSummary("Runs one of a plugin's actions, such as sending a test notification, with the values typed, saved or not, and says what happened.");
        plugins.MapPost("/{pluginId}/pages/{page}", (string pluginId, string page, PageRequest request, INaqel naqel, CancellationToken cancellationToken) =>
            naqel.Plugins.ShowPageAsync(pluginId, page, request, cancellationToken))
            .WithName("ShowPluginPage").WithSummary("Shows one of a plugin's pages, such as a search, with what's typed in it, or does what one of its buttons says, and answers its view, links to add, or what happened.");

        plugins.MapGet("/{pluginId}/entries", (string pluginId, INaqel naqel, CancellationToken cancellationToken) => naqel.Plugins.ListEntriesAsync(pluginId, cancellationToken))
            .WithName("ListPluginEntries").WithSummary("A plugin's entries, of each kind it keeps a list of, such as webhooks, in the order they were added; secret values aren't returned, only which are set.");

        plugins.MapPost("/{pluginId}/entries", async Task<Created<PluginEntryInfo>> (string pluginId, AddPluginEntryRequest request, INaqel naqel, HttpContext context, CancellationToken cancellationToken) =>
        {
            var entry = await naqel.Plugins.AddEntryAsync(pluginId, request, cancellationToken).ConfigureAwait(false);
            return TypedResults.Created($"{context.Request.PathBase}/api/{NaqelServer.ApiVersion}/plugins/{Uri.EscapeDataString(pluginId)}/entries/{entry.Id}", entry);
        })
            .WithName("AddPluginEntry").WithSummary("Adds an entry to one of a plugin's lists, such as a webhook; a setting not given has its default.");

        plugins.MapPut("/{pluginId}/entries/{entryId}", (string pluginId, string entryId, UpdatePluginEntryRequest request, INaqel naqel, CancellationToken cancellationToken) =>
            naqel.Plugins.UpdateEntryAsync(pluginId, entryId, request, cancellationToken))
            .WithName("UpdatePluginEntry").WithSummary("Changes an entry's name and settings, which replace those it had; a secret setting not given keeps its value, and one given as empty has none.");

        plugins.MapDelete("/{pluginId}/entries/{entryId}", (string pluginId, string entryId, INaqel naqel, CancellationToken cancellationToken) =>
            Endpoints.Done(naqel.Plugins.RemoveEntryAsync(pluginId, entryId, cancellationToken)))
            .WithName("RemovePluginEntry").WithSummary("Removes an entry from a plugin's list.");
    }
}
