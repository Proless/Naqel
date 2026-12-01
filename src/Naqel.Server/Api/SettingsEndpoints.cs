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
    }
}
