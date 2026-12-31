using Naqel.Files;
using Naqel.Plugins;

namespace Naqel.Manager;

/// <summary>
/// Which queued transfers start, and when: in the order they were added, while fewer than allowed run, at all and with either
/// of their ends; those that wait for a time, or for another with one of their ends to be done, are passed over until then. Everything but the
/// maximums is only under the transfers' lock.
/// </summary>
/// <param name="transfers">The manager's transfers</param>
/// <param name="resolvers">Say where the content of a transfer's link comes from</param>
/// <param name="locations">Say whether what a transfer reads from and saves to is there</param>
/// <param name="files">Say whether another transfer writes the file one is to replace</param>
/// <param name="workFolders">Say whether the folder transfers work in is there, and has room</param>
/// <param name="disks">Say whether the disk a transfer saves to has room for it</param>
/// <param name="routes">Say whether a transfer needs that</param>
/// <param name="time">The clock</param>
/// <param name="waited">Called when the first of the transfers that wait may be tried again</param>
internal sealed class TransferSchedule(TransferTable transfers, ResolverCatalog resolvers, StorageLocations locations, WrittenFiles files, WorkFolders workFolders, DiskRoom disks, StorageRoutes routes, TimeProvider time, Action waited) : IAsyncDisposable
{
    /// <summary>How often a location whose storage is missing is looked at again, while transfers wait for it.</summary>
    internal static readonly TimeSpan LooksAgain = TimeSpan.FromSeconds(30);

    private readonly ITimer _waits = time.CreateTimer(_ => waited(), state: null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    private int _maxActive;
    private int _maxActivePerHost;

    /// <summary>How many transfers may run at once.</summary>
    public int MaxActive
    {
        get => Volatile.Read(ref _maxActive);
        set => Volatile.Write(ref _maxActive, value);
    }

    /// <summary>How many transfers may run at once with one site or server, 0 for no limit.</summary>
    public int MaxActivePerHost
    {
        get => Volatile.Read(ref _maxActivePerHost);
        set => Volatile.Write(ref _maxActivePerHost, value);
    }

    /// <summary>Starts the queued transfers that may start now.</summary>
    public async Task StartQueuedAsync()
    {
        var now = transfers.Now;
        var active = transfers.All.Count(transfer => transfer.Info.State.IsActive());
        var looks = new DiskRoom.Looks();
        if (active < MaxActive || transfers.All.Exists(IsHeld))
        {
            await HoldAsync(now, looks).ConfigureAwait(false);
        }
        Dictionary<string, int>? activeByHost = null;
        // Once for all, as thousands can wait for the same host
        IReadOnlyList<CatalogResolver>? known = null;
        foreach (var transfer in transfers.All.Where(transfer => IsDue(transfer, now) && !IsHeld(transfer)).ToList())
        {
            if (active >= MaxActive || transfers.Shutdown.IsCancellationRequested)
            {
                break;
            }
            known ??= resolvers.All;
            activeByHost ??= transfers.All.Where(running => running.Info.State.IsActive()).SelectMany(running => HostsOf(running, known))
                .CountBy(host => host.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(StringComparer.OrdinalIgnoreCase);
            var hosts = HostsOf(transfer, known);
            if (hosts.Exists(host => (host.MaxActiveTransfers ?? MaxActivePerHost) is > 0 and var most && activeByHost.GetValueOrDefault(host.Name) >= most))
            {
                continue;
            }
            // Beside those just started
            if (await disks.LackingAsync(transfer, looks: looks).ConfigureAwait(false) is { } lacking)
            {
                await FailAsync(transfer, lacking).ConfigureAwait(false);
                continue;
            }
            await StartAsync(transfer).ConfigureAwait(false);
            if (transfer.Info.State.IsActive())
            {
                active++;
                foreach (var host in hosts)
                {
                    activeByHost[host.Name] = activeByHost.GetValueOrDefault(host.Name) + 1;
                }
            }
        }
        if (!transfers.Shutdown.IsCancellationRequested)
        {
            var next = transfers.All.Where(transfer => transfer.Info.State == TransferStatus.Queued && transfer.Info.WaitsUntil > now).Min(transfer => transfer.Info.WaitsUntil);
            if (transfers.All.Exists(IsHeld) && !(next < now + LooksAgain))
            {
                next = now + LooksAgain;
            }
            // Rounded up, as a timer that goes off a moment early would find the transfer still waiting
            _waits.Change(next is { } until ? until - now + TimeSpan.FromMilliseconds(1) : Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        }
    }

    private static bool IsDue(ManagedTransfer transfer, DateTimeOffset now) => transfer.Info.State == TransferStatus.Queued && transfer.Holds == 0 && !(transfer.Info.WaitsUntil > now);

    // A queued transfer has an error only while it waits: for a time, or, without one, for a location's storage, for a file or for
    // room in the work folder or on the disk
    private static bool IsHeld(ManagedTransfer transfer) => transfer.Info is { State: TransferStatus.Queued, Error: not null, WaitsUntil: null };

    // Has the queued transfers whose storage is missing, or whose file another transfer writes, wait for it, and those that have it
    // again wait for their turn
    private async Task HoldAsync(DateTimeOffset now, DiskRoom.Looks looks)
    {
        var asked = new Dictionary<string, TransferError?>(StringComparer.Ordinal);
        // The first of those that wait for a file has it next, and may be on its way to it already
        var given = transfers.All.Where(transfer => transfer.Info.State.IsActive()).Select(transfer => files.WaitOf(transfer.Info.Id)?.Key).OfType<string>().ToHashSet(StringComparer.Ordinal);
        var changed = new List<(ManagedTransfer Transfer, TransferError? Missing)>();
        foreach (var transfer in transfers.All.Where(transfer => IsDue(transfer, now)))
        {
            var missing = await MissingAsync(transfer, asked, fresh: false).ConfigureAwait(false);
            if (missing == null && files.WaitOf(transfer.Info.Id) is { } wait && (files.IsWritten(wait.Key) || !given.Add(wait.Key)))
            {
                missing = FileInUse.ErrorFor(wait.Name);
            }
            missing ??= workFolders.WaitOf(transfer.Info.Id);
            // One that can never have the room fails once it's its turn
            if (missing == null && await disks.LackingAsync(transfer, looks: looks).ConfigureAwait(false) is { IsTransient: true } lacking)
            {
                missing = lacking;
            }
            // By its words, as an error is equal only to itself
            if (missing == null ? IsHeld(transfer) : missing.Message != transfer.Info.Error?.Message || !IsHeld(transfer))
            {
                changed.Add((transfer, missing));
            }
        }
        if (changed.Count > 0)
        {
            await transfers.TogetherAsync(async () =>
            {
                foreach (var (transfer, missing) in changed)
                {
                    await transfers.ChangeAsync(transfer, transfer.Info with { Error = missing, WaitsUntil = null }, TransferEventKind.StateChanged).ConfigureAwait(false);
                }
            }).ConfigureAwait(false);
        }
    }

    // Each location asked once for all of the transfers, as thousands can use the same
    private async Task<TransferError?> MissingAsync(ManagedTransfer transfer, Dictionary<string, TransferError?> asked, bool fresh)
    {
        foreach (var end in new[] { transfer.Info.Destination, transfer.Info.Source })
        {
            if (!locations.CanResolve(end))
            {
                continue;
            }
            if (!asked.TryGetValue(end.Host, out var missing))
            {
                asked[end.Host] = missing = await locations.MissingAsync(end, fresh, transfers.Shutdown).ConfigureAwait(false);
            }
            // What it's from isn't needed anymore once all of it is in its work folder
            if (missing != null && (end == transfer.Info.Destination || !await HasCollectedAsync(transfer).ConfigureAwait(false)))
            {
                return missing;
            }
        }
        if (transfer.Engine is not { } engine || routes.Find(engine.Needs, transfer.Info.Destination) is not (StorageRoute.WorkFolder or StorageRoute.InOrder))
        {
            return null;
        }
        if (engine.Needs == StorageNeeds.LocalFolder && routes.FolderOf(transfer.Info.Destination) is { } folder)
        {
            await workFolders.WorkWithinAsync(transfer.Info.Id, folder, transfers.Shutdown).ConfigureAwait(false);
        }
        return await workFolders.MissingAsync(transfer.Info.Id, fresh, transfers.Shutdown).ConfigureAwait(false);
    }

    private async Task<bool> HasCollectedAsync(ManagedTransfer transfer) =>
        transfer.Engine is NaqelEngine && await workFolders.MissingAsync(transfer.Info.Id, fresh: false, transfers.Shutdown).ConfigureAwait(false) == null && CollectedFiles.HasAll(workFolders.Of(transfer.Info.Id));

    /// <summary>
    /// Takes in that a transfer failed: one whose location's storage, or the folder it works in, is missing waits in the queue until
    /// it's back, one that's to replace a file another transfer writes until that's done, and one that has no room to work, or on the disk, until
    /// it has; one asked to come back later waits there, unless it has only been waiting for too long; any other failed.
    /// </summary>
    public async Task FailAsync(ManagedTransfer transfer, TransferError error)
    {
        if (await MissingAsync(transfer, new Dictionary<string, TransferError?>(StringComparer.Ordinal), fresh: true).ConfigureAwait(false) is { } missing
            || FileInUse.Is(missing = error) || missing.Key is WorkFolderErrors.FullKey or DiskErrors.FullKey
            || error is { Kind: TransferErrorKind.InsufficientStorage, Key: null } && await disks.LackingAsync(transfer, full: true).ConfigureAwait(false) is { IsTransient: true } full && (missing = full) != null)
        {
            if (missing.Key == WorkFolderErrors.FullKey)
            {
                workFolders.Wait(transfer.Info.Id, missing);
            }
            transfer.WaitingSince = null;
            await transfers.ChangeAsync(transfer, transfer.Info with { State = TransferStatus.Queued, Error = missing, WaitsUntil = null }, TransferEventKind.StateChanged).ConfigureAwait(false);
            return;
        }
        if (error.RetryDelay is { } delay && delay >= TransferManager.ShortestWait && delay <= TransferManager.LongestWait)
        {
            var now = transfers.Now;
            if (transfer.WaitingSince == null || transfer.Info.Progress.Transferred > transfer.TransferredWhenWaiting)
            {
                transfer.WaitingSince = now;
                transfer.TransferredWhenWaiting = transfer.Info.Progress.Transferred;
            }
            if (now + delay - transfer.WaitingSince <= TransferManager.LongestWait)
            {
                await transfers.ChangeAsync(transfer, transfer.Info with { State = TransferStatus.Queued, Error = error, WaitsUntil = now + delay }, TransferEventKind.StateChanged).ConfigureAwait(false);
                return;
            }
        }
        await transfers.ChangeAsync(transfer, transfer.Info with { State = TransferStatus.Failed, Error = error }, TransferEventKind.Failed).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync() => _waits.DisposeAsync();

    private async Task StartAsync(ManagedTransfer transfer)
    {
        try
        {
            transfer.StartedAfter = ManagerMessage.Last;
            // One that said before how much it is was looked at just now, by what it had when it stopped, which an engine may not
            // say again at once as it goes on
            transfer.HasRoom = transfer.Info.Progress.Total != null;
            if (transfer.Engine == null)
            {
                throw new InvalidOperationException($"The engine {transfer.Info.Engine} isn't available");
            }
            if (transfer.EngineTransfer == null)
            {
                transfer.EngineTransfer = await transfer.Engine.AddAsync(transfer.Request, transfers.Shutdown).ConfigureAwait(false);
                transfer.EngineTransferId = transfer.EngineTransfer.Id;
            }
            else
            {
                await transfer.EngineTransfer.ResumeAsync(transfers.Shutdown).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (!transfers.Shutdown.IsCancellationRequested)
        {
            await FailAsync(transfer, TransferError.From(ex)).ConfigureAwait(false);
            return;
        }

        // The engine's reports take it from here; until the first arrives, the transfer is preparing
        transfer.Info = transfer.Info with { Progress = transfer.EngineTransfer.Snapshot };
        await transfers.ChangeAsync(transfer, transfer.Info with { State = TransferStatus.Preparing, WaitsUntil = null, Error = null }, TransferEventKind.Started).ConfigureAwait(false);
    }

    // Both ends of a transfer, as far as they're counted, or the one where they're the same
    private List<TransferHost> HostsOf(ManagedTransfer transfer, IReadOnlyList<CatalogResolver> known)
    {
        var hosts = new List<TransferHost>(2);
        if (SourceOf(transfer, known) is { } source)
        {
            hosts.Add(source);
        }
        if (EndOf(transfer.Info.Destination) is { } destination && !hosts.Exists(host => string.Equals(host.Name, destination.Name, StringComparison.OrdinalIgnoreCase)))
        {
            hosts.Add(destination);
        }
        return hosts;
    }

    // Where a transfer's content comes from, as its resolver says, or else its source
    private TransferHost? SourceOf(ManagedTransfer transfer, IReadOnlyList<CatalogResolver> known)
    {
        var source = transfer.Info.Source;
        try
        {
            if (transfer.Engine != null && known.FirstOrDefault(resolver => resolver.Name == transfer.Info.Resolver)?.HostOf(source) is { Name.Length: > 0 } host)
            {
                return host;
            }
        }
#pragma warning disable CA1031 // A plugin that can't say mustn't stop the queue
        catch (Exception)
#pragma warning restore CA1031
        {
            // The source's own, then
        }
        // Another engine only opens what's in a location, such as a torrent file, and gets the content elsewhere
        return source.IsAbsoluteUri && source.Scheme == StorageLocations.Scheme && transfer.Engine is not NaqelEngine ? null : EndOf(source);
    }

    // A location, or the host in a link; none for a folder of this computer that has no limit of its own, and for a link
    // without a host, such as a magnet link
    private TransferHost? EndOf(Uri end)
    {
        if (!end.IsAbsoluteUri || end.IsFile)
        {
            return null;
        }
        if (end.Scheme == StorageLocations.Scheme)
        {
            return locations.Find(end.Host) is { } location && (location.MaxActiveTransfers != null || location.Storage is not FileStorage)
                ? new TransferHost($"{StorageLocations.Scheme}:{location.Name}") { MaxActiveTransfers = location.MaxActiveTransfers } : null;
        }
        return end.IdnHost is { Length: > 0 } name ? new TransferHost(name.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? name[4..] : name) : null;
    }
}
