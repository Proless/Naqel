using Naqel.Contracts;

namespace Naqel.Application;

internal sealed class ResolverOperations(NaqelApp app) : IResolverOperations
{
    // The most links looked at together; more than anyone pastes, and few enough to answer at once
    private const int MostLinks = 10_000;

    public Task<IReadOnlyList<ResolverInfo>> ListAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<ResolverInfo>>([.. app.Manager.Resolvers.All.Select(resolver => new ResolverInfo(resolver.Name, resolver.Title, resolver.Engine.Name)
        {
            PluginId = app.PluginIdOf(resolver.Name),
            Service = app.ServiceOf(resolver.Name),
            AcceptsAnyLink = resolver.AcceptsAnyLink,
            Needs = resolver.Engine.Needs,
            TransferSettings = resolver.TransferSettings
        })]);

    public Task<IReadOnlyList<LinkResolvers>> FindAsync(FindResolversRequest request, CancellationToken cancellationToken = default) => Errors.Guard(() =>
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Links.Count > MostLinks)
        {
            throw Errors.Invalid("resolvers.tooManyLinks", ("most", MostLinks));
        }
        var resolvers = app.Manager.Resolvers.All;
        return Task.FromResult<IReadOnlyList<LinkResolvers>>([.. request.Links.Select(link => link is { IsAbsoluteUri: true }
            ? new LinkResolvers([.. resolvers.Where(resolver => resolver.CanHandle(link, request.Destination)).Select(resolver => resolver.Name)],
                resolvers.FirstOrDefault(resolver => resolver.HandlesAutomatically(link, request.Destination))?.Name)
            : new LinkResolvers([], null))]);
    });
}
