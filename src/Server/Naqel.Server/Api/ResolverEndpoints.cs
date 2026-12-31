using Naqel.Contracts;

namespace Naqel.Server.Api;

/// <summary>
/// <see cref="IResolverOperations"/> under <c>/resolvers</c>.
/// </summary>
internal static class ResolverEndpoints
{
    public static void MapResolvers(this IEndpointRouteBuilder api)
    {
        var resolvers = api.MapGroup("/resolvers").WithTags("Resolvers");

        resolvers.MapGet("/", (INaqel naqel, CancellationToken cancellationToken) => naqel.Resolvers.ListAsync(cancellationToken))
            .WithName("ListResolvers").WithSummary("The resolvers, which say how Naqel gets at what a link leads to, in the order a new transfer is offered to them.");

        resolvers.MapPost("/find", (FindResolversRequest request, INaqel naqel, CancellationToken cancellationToken) => naqel.Resolvers.FindAsync(request, cancellationToken))
            .WithName("FindResolvers").WithSummary("Which resolvers take each of some links, to choose from, and the one each goes to while none is chosen.");
    }
}
