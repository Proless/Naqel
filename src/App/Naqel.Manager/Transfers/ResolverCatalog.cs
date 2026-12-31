using Naqel.Plugins;

namespace Naqel.Manager;

/// <summary>
/// The resolvers a transfer can go to, and which of them takes a link: the engines, and those plugins added to Naqel's own.
/// </summary>
public sealed class ResolverCatalog
{
    private readonly Func<IReadOnlyList<ITransferEngine>> _engines;
    private volatile string[] _order;

    internal ResolverCatalog(Func<IReadOnlyList<ITransferEngine>> engines, IEnumerable<string> order)
    {
        _engines = engines;
        _order = [.. order];
    }

    /// <summary>
    /// The resolvers there are now, in the order a new transfer is offered to them while none is chosen for it: the engines, and
    /// before Naqel's own those plugins added to it, but as <see cref="Order"/> says.
    /// </summary>
    public IReadOnlyList<CatalogResolver> All
    {
        get
        {
            var resolvers = _engines().SelectMany(engine => (IEnumerable<CatalogResolver>)
                [.. engine is NaqelEngine own ? own.AddedResolvers.Select(added => new CatalogResolver(own, added)) : [], new CatalogResolver(engine)]).ToList();
            var order = _order;
            if (order.Length == 0)
            {
                return resolvers;
            }
            // One the order doesn't name yet, as its plugin is new, goes before Naqel's own, which would take most links from it
            var last = Array.IndexOf(order, NaqelEngine.EngineName) is >= 0 and var own ? own : order.Length;
            return [.. resolvers.OrderBy(resolver => Array.IndexOf(order, resolver.Name) is >= 0 and var place ? place : last - 0.5)];
        }
    }

    /// <summary>
    /// The resolvers' names in the order the user wants; empty for the engines' order. It counts for transfers added from then on.
    /// </summary>
    public IReadOnlyList<string> Order
    {
        get => _order;
        set => _order = [.. value ?? throw new ArgumentNullException(nameof(value))];
    }

    /// <summary>
    /// The resolver a transfer for <paramref name="reference"/> goes to: the one named, or else the first that takes it.
    /// </summary>
    /// <param name="reference">The link</param>
    /// <param name="destination">Where it goes, or <c>null</c> while that isn't known</param>
    /// <param name="name">The resolver's name, or <c>null</c></param>
    /// <exception cref="TransferException">No resolver takes <paramref name="reference"/>, or the one named doesn't
    /// (<see cref="TransferErrorKind.Unsupported"/>)</exception>
    /// <exception cref="ArgumentException">There's no resolver named <paramref name="name"/></exception>
    public CatalogResolver Match(Uri reference, Uri? destination = null, string? name = null)
    {
        ArgumentNullException.ThrowIfNull(reference);
        if (name == null)
        {
            return FindHandlers(reference, destination).FirstOrDefault()
                ?? throw new TransferException($"No engine handles {LinkPasswords.Without(reference)}", TransferErrorKind.Unsupported, side: TransferSide.Source);
        }
        var named = Find(name) ?? throw new ArgumentException($"There's no resolver {name}", nameof(name));
        return named.AcceptsAnyLink || named.CanHandle(reference, destination)
            ? named
            : throw new TransferException($"The resolver {name} doesn't support {LinkPasswords.Without(reference)}", TransferErrorKind.Unsupported, side: TransferSide.Source);
    }

    /// <summary>The resolver called <paramref name="name"/>, or <c>null</c>.</summary>
    public CatalogResolver? Find(string name) => All.FirstOrDefault(resolver => resolver.Name == name);

    /// <summary>The resolvers that take a link while none is chosen for it, in order.</summary>
    internal IEnumerable<CatalogResolver> FindHandlers(Uri reference, Uri? destination) => All.Where(resolver => resolver.HandlesAutomatically(reference, destination));
}
