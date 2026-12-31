using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Naqel.Plugins;
using Naqel.Storage;

namespace Naqel.Manager;

/// <summary>
/// The storage locations transfers can save to and read from, named by references such as
/// <c>location://media/movies/</c>. It resolves sources and targets in them, so Naqel's own engine, and anything else
/// that takes resolvers, can use every location without knowing what storage it is.
/// </summary>
/// <remarks>
/// A location's name is the host of its references, and hosts ignore case, so names are lowercase letters, digits and
/// hyphens. Locations can be added and removed while transfers run. Every <c>location:</c> reference is this resolver's, so a
/// transfer whose location is gone fails with <see cref="TransferErrorKind.NotFound"/>, naming the location, when it next
/// resolves it.
/// </remarks>
public sealed partial class StorageLocations : ISourceResolver, ITargetResolver, IStorageLocator
{
    /// <summary>
    /// The scheme of location references.
    /// </summary>
    public const string Scheme = "location";

    /// <summary>
    /// The folder at a location's top that things the user deleted wait in, to be restored or deleted for good; a transfer that
    /// reads the whole location leaves it out.
    /// </summary>
    public const string TrashFolder = ".naqel-trash";

    /// <summary>
    /// The folder in one the user gives Naqel to work in, which may be in a location, that everything Naqel works on is in; a
    /// transfer that reads the whole location leaves it out too.
    /// </summary>
    public const string WorkFolder = ".naqel-work";

    private readonly Lock _lock = new();
    private volatile Entry[] _entries = [];

    /// <summary>
    /// Every location, in the order they were added.
    /// </summary>
    public IReadOnlyList<StorageLocation> All => [.. _entries.Select(entry => entry.Location)];

    /// <summary>
    /// Says why what holds a location isn't there now, such as a share that isn't mounted, or <c>null</c> where it is;
    /// asked before a transfer reads or saves there, anew where <c>fresh</c>, or as it was a moment ago. <c>null</c> to never
    /// ask. It answers soon, whatever the storage does.
    /// </summary>
    public Func<StorageLocation, bool, CancellationToken, Task<TransferError?>>? Missing { get; set; }

    /// <summary>
    /// The reference for <paramref name="path"/> in the location <paramref name="name"/>, such as
    /// <c>location://media/My%20Trip/</c>.
    /// </summary>
    /// <param name="name">The location's name</param>
    /// <param name="path">A path in it, in the form <see cref="RelativePath"/> describes; empty for its root</param>
    /// <param name="folder">Whether the path is a folder, so the reference ends with <c>/</c></param>
    public static Uri UriOf(string name, string path = "", bool folder = true)
    {
        ArgumentNullException.ThrowIfNull(name);
        var segments = RelativePath.Split(path).Select(Uri.EscapeDataString);
        var text = $"{Scheme}://{name}/{string.Join('/', segments)}";
        return new Uri(folder && path.Length > 0 ? text + "/" : text);
    }

    /// <summary>
    /// Adds a location.
    /// </summary>
    /// <param name="name">Its name</param>
    /// <param name="storage">Where its files live</param>
    /// <param name="maxActiveTransfers">Its <see cref="StorageLocation.MaxActiveTransfers"/></param>
    /// <exception cref="ArgumentException">The name isn't lowercase letters, digits and hyphens, or a location has it already</exception>
    public StorageLocation Add(string name, IStorage storage, int? maxActiveTransfers = null)
    {
        var entry = EntryFor(name, storage, maxActiveTransfers);
        lock (_lock)
        {
            if (_entries.Any(existing => existing.Location.Name == name))
            {
                throw new ArgumentException($"There's a location '{name}' already", nameof(name));
            }
            _entries = [.. _entries, entry];
        }
        return entry.Location;
    }

    /// <summary>
    /// Adds a location, or replaces the one with its name, at once: transfers that resolved it before go on with the storage
    /// they have, and the next to resolve it get <paramref name="storage"/>. The parameters are those of <see cref="Add"/>.
    /// </summary>
    /// <exception cref="ArgumentException">The name isn't lowercase letters, digits and hyphens</exception>
    public StorageLocation Set(string name, IStorage storage, int? maxActiveTransfers = null)
    {
        var entry = EntryFor(name, storage, maxActiveTransfers);
        lock (_lock)
        {
            var index = Array.FindIndex(_entries, existing => existing.Location.Name == name);
            _entries = index < 0 ? [.. _entries, entry] : [.. _entries[..index], entry, .. _entries[(index + 1)..]];
        }
        return entry.Location;
    }

    /// <summary>
    /// Removes a location; its files stay where they are.
    /// </summary>
    /// <returns>Whether there was such a location</returns>
    public bool Remove(string name)
    {
        lock (_lock)
        {
            var kept = _entries.Where(entry => entry.Location.Name != name).ToArray();
            var removed = kept.Length != _entries.Length;
            _entries = kept;
            return removed;
        }
    }

    /// <summary>
    /// The location named <paramref name="name"/>, or <c>null</c>.
    /// </summary>
    public StorageLocation? Find(string name) => Array.Find(_entries, entry => entry.Location.Name == name)?.Location;

    /// <summary>
    /// Whether <paramref name="reference"/> is a location reference, such as <c>location://media/a.txt</c>, whether or
    /// not that location exists.
    /// </summary>
    public bool CanResolve(Uri reference) => reference is { IsAbsoluteUri: true } && reference.Scheme == Scheme;

    /// <inheritdoc />
    public async IAsyncEnumerable<Resolved> ResolveAsync(Uri reference, ResolveContext context, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var entry = EntryOf(reference) ?? throw NoSuchLocation(reference, TransferSide.Source);
        await ThrowIfMissingAsync(reference, TransferSide.Source, cancellationToken).ConfigureAwait(false);
        var whole = reference.AbsolutePath.Trim('/').Length == 0;
        await foreach (var resolved in entry.Sources.ResolveAsync(reference, context, cancellationToken).ConfigureAwait(false))
        {
            if (whole && IsNaqels(resolved.Path))
            {
                continue;
            }
            yield return resolved;
        }
    }

    /// <inheritdoc />
    public async ValueTask<ITransferTarget> ResolveAsync(Uri destination, string relativePath, SourceInfo? info, ResolveContext context, CancellationToken cancellationToken)
    {
        var entry = EntryOf(destination) ?? throw NoSuchLocation(destination, TransferSide.Target);
        await ThrowIfMissingAsync(destination, TransferSide.Target, cancellationToken).ConfigureAwait(false);
        return await entry.Targets.ResolveAsync(destination, relativePath, info, context, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public bool TryLocate(Uri reference, [NotNullWhen(true)] out IStorage? storage, [NotNullWhen(true)] out string? path)
    {
        if (EntryOf(reference) is { } entry)
        {
            return entry.Sources.TryLocate(reference, out storage, out path);
        }
        (storage, path) = (null, null);
        return false;
    }

    /// <summary>
    /// Why what holds the location <paramref name="reference"/> is in isn't there now (<see cref="Missing"/>), or
    /// <c>null</c>, as for anything that isn't in a location.
    /// </summary>
    internal async Task<TransferError?> MissingAsync(Uri reference, bool fresh, CancellationToken cancellationToken) =>
        Missing is { } missing && EntryOf(reference) is { } entry ? await missing(entry.Location, fresh, cancellationToken).ConfigureAwait(false) : null;

    /// <summary>What a transfer fails with where its location's storage is missing.</summary>
    internal static TransferException Gone(TransferError missing, TransferSide side) => new(missing.Message, missing.Kind, isTransient: missing.IsTransient, side: side);

    /// <summary>
    /// Whether what's at a path in a location is Naqel's own, the trash and what it works on, which isn't shown among the
    /// user's files, whatever case the storage takes it in.
    /// </summary>
    public static bool IsNaqels(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var top = path.Contains('/', StringComparison.Ordinal) ? path[..path.IndexOf('/', StringComparison.Ordinal)] : path;
        return top.Equals(TrashFolder, StringComparison.OrdinalIgnoreCase) || top.Equals(WorkFolder, StringComparison.OrdinalIgnoreCase);
    }

    private async Task ThrowIfMissingAsync(Uri reference, TransferSide side, CancellationToken cancellationToken)
    {
        if (await MissingAsync(reference, fresh: false, cancellationToken).ConfigureAwait(false) is { } missing)
        {
            throw Gone(missing, side);
        }
    }

    private static Entry EntryFor(string name, IStorage storage, int? maxActiveTransfers)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(storage);
        if (!ValidName().IsMatch(name))
        {
            throw new ArgumentException($"'{name}' isn't a location name: use lowercase letters, digits and hyphens, starting with a letter or digit", nameof(name));
        }
        var location = new StorageLocation(name, storage) { MaxActiveTransfers = maxActiveTransfers };
        return new Entry(location, new StorageSourceResolver(location.Uri, storage), new StorageTargetResolver(location.Uri, storage));
    }

    private Entry? EntryOf(Uri? reference) =>
        reference is { IsAbsoluteUri: true } && reference.Scheme == Scheme
            ? Array.Find(_entries, entry => entry.Location.Name == reference.Host)
            : null;

    private static TransferException NoSuchLocation(Uri reference, TransferSide side) =>
        new($"There's no storage location '{reference.Host}'", TransferErrorKind.NotFound, side: side);

    [GeneratedRegex("^[a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?$")]
    private static partial Regex ValidName();

    private sealed record Entry(StorageLocation Location, StorageSourceResolver Sources, StorageTargetResolver Targets);
}
