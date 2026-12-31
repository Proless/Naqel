using Naqel.Contracts;

namespace Naqel.Server.Api;

/// <summary>
/// <see cref="ISettingsOperations"/> under <c>/settings</c>.
/// </summary>
internal static class SettingsEndpoints
{
    public static void MapSettings(this IEndpointRouteBuilder api)
    {
        var settings = api.MapGroup("/settings").WithTags("Settings");

        settings.MapGet("/", (INaqel naqel, CancellationToken cancellationToken) => naqel.Settings.GetAsync(cancellationToken))
            .WithName("GetSettings").WithSummary("Naqel's own settings.");

        settings.MapPut("/", (NaqelSettings value, INaqel naqel, CancellationToken cancellationToken) => naqel.Settings.SetAsync(value, cancellationToken))
            .WithName("SetSettings").WithSummary("Replaces Naqel's settings, and returns them as they're kept.");

        settings.MapGet("/work-folder", (INaqel naqel, CancellationToken cancellationToken) => naqel.Settings.GetWorkFolderAsync(cancellationToken))
            .WithName("GetWorkFolder").WithSummary("The folder transfers work in where they need one, what holds it, how much room it has, and why it can't be used where it can't.");

        settings.MapPost("/work-folder/test", (WorkFolderRequest request, INaqel naqel, CancellationToken cancellationToken) =>
            naqel.Settings.TestWorkFolderAsync(request.Path, cancellationToken))
            .WithName("TestWorkFolder").WithSummary("Tries whether transfers can work in a folder, as is done before the settings keep it: writes a file there, reads it back, renames and deletes it.");

        settings.MapPost("/work-folder/use-without-mount", (WorkFolderRequest request, INaqel naqel, CancellationToken cancellationToken) =>
            naqel.Settings.UseWorkFolderWithoutMountAsync(request.Path, cancellationToken))
            .WithName("UseWorkFolderWithoutMount").WithSummary("Goes on with a work folder as it is, though the share or the disk it was on isn't there; the transfers that waited for that go on.");
    }
}
