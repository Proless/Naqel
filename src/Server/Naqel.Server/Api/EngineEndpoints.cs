using Naqel.Contracts;

namespace Naqel.Server.Api;

/// <summary>
/// <see cref="IEngineOperations"/> under <c>/engines</c>.
/// </summary>
internal static class EngineEndpoints
{
    public static void MapEngines(this IEndpointRouteBuilder api)
    {
        var engines = api.MapGroup("/engines").WithTags("Engines");

        engines.MapGet("/", (INaqel naqel, CancellationToken cancellationToken) => naqel.Engines.ListAsync(cancellationToken))
            .WithName("ListEngines").WithSummary("The engines that run jobs, in the order they're offered new ones: those of plugins first, Naqel's own last.");
    }
}
