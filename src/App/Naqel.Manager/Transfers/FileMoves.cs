using Naqel.Plugins;

namespace Naqel.Manager;

/// <summary>
/// The user's moves of files in the locations, with the transfers kept in step: completed ones find their files where they are
/// then, and one that shares them, such as a torrent, stops for the move and goes on after.
/// </summary>
/// <param name="transfers">The manager's transfers</param>
/// <param name="saved">The files they saved</param>
/// <param name="released">Called when a queued transfer may start again</param>
/// <param name="faulted">Hears of a transfer whose files couldn't be followed, and of an engine that couldn't go on after a move</param>
#pragma warning disable CA1001 // As the transfers' lock, it holds nothing the collector doesn't free
internal sealed class FileMoves(TransferTable transfers, SavedFiles saved, Action released, Action<Exception> faulted)
#pragma warning restore CA1001
{
    // How long a transfer's move waits for one that was completed before to be so again, as a torrent is a moment after a restart
    private static readonly TimeSpan LongestCompleting = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan BetweenLooks = TimeSpan.FromSeconds(1);

    // One after another, but the storage's part, which may take a while, holds up nothing else
    private readonly SemaphoreSlim _turns = new(1, 1);

    /// <inheritdoc cref="TransferManager.MoveFilesAsync"/>
    public async Task<T> MoveAsync<T>(ItemMove planned, bool deleting, Func<Task<(T Result, string Path)>> move, CancellationToken cancellationToken)
    {
        await _turns.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var held = new List<ManagedTransfer>();
            try
            {
                var affected = await transfers.WhileRunningAsync(() => HoldUsersAsync(planned, deleting, held), transfers.Shutdown).ConfigureAwait(false);
                var (result, path) = await move().ConfigureAwait(false);
                await transfers.UnderLockAsync(() => FollowAsync(affected, planned with { To = path }), transfers.Shutdown).ConfigureAwait(false);
                return result;
            }
            finally
            {
                // Also where it never came to the move, as one of them couldn't stop
                await transfers.UnderLockAsync(() => ReleaseAsync(held), transfers.Shutdown).ConfigureAwait(false);
            }
        }
        finally
        {
            _turns.Release();
        }
    }

    /// <summary>
    /// Has the transfers that share what a transfer moves stop until it's done (<see cref="Hold.DisposeAsync"/>). The transfer itself, which
    /// isn't completed, keeps everyone else from the files meanwhile.
    /// </summary>
    /// <param name="transferId">The transfer that moves them</param>
    /// <param name="planned">What it moves, and where to</param>
    /// <param name="cancellationToken">Stops waiting for the transfers; once they stop, it isn't stopped</param>
    /// <exception cref="FilesInUseException">Another transfer that isn't completed reads or saves it; none was stopped</exception>
    public async Task<Hold> HoldAsync(string transferId, ItemMove planned, CancellationToken cancellationToken)
    {
        for (var waited = TimeSpan.Zero; ; waited += BetweenLooks)
        {
            await _turns.WaitAsync(cancellationToken).ConfigureAwait(false);
            var held = new List<ManagedTransfer>();
            try
            {
                var affected = await transfers.WhileRunningAsync(() => HoldUsersAsync(planned, deleting: false, held, transferId), cancellationToken).ConfigureAwait(false);
                return new Hold(this, planned, affected, held);
            }
            catch (FilesInUseException ex) when (ex.Transfers.All(transfer => transfer.Completed != null) && waited < LongestCompleting)
            {
                // A completed one that's about to share again
            }
            catch (Exception)
            {
                Release(held);
                throw;
            }
            finally
            {
                _turns.Release();
            }
            await Task.Delay(BetweenLooks, cancellationToken).ConfigureAwait(false);
        }
    }

    // Lets go of transfers once their turn comes. The transfer that moved doesn't wait for that: whoever stops it may have the turn
    private void Release(List<ManagedTransfer> held)
    {
        if (held.Count > 0)
        {
            _ = Task.Run(async () =>
            {
                try
                {
                    await transfers.UnderLockAsync(() => ReleaseAsync(held), transfers.Shutdown).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (transfers.Shutdown.IsCancellationRequested)
                {
                    // They go on after the next start
                }
            }, CancellationToken.None);
        }
    }

    // The transfers whose files move, with those files, once none that isn't completed uses them, and those that share them held
    private async Task<List<Affected>> HoldUsersAsync(ItemMove planned, bool deleting, List<ManagedTransfer> held, string? except = null)
    {
        var affected = new List<Affected>();
        var sharing = new List<ManagedTransfer>();
        var inUse = new List<TransferInfo>();
        foreach (var transfer in transfers.All.Where(transfer => transfer.Info.Id != except))
        {
            var files = planned.PathOf(transfer.Info.Destination) != null || transfer.Info.MovedTo.Contains(planned.Location)
                ? await FilesOfAsync(transfer, planned.Location).ConfigureAwait(false) : [];
            var saves = planned.PathOf(transfer.Info.Destination) is { } folder && planned.Moves(folder);
            // What a transfer copies or uploads, or a folder that's in
            var reads = planned.PathOf(transfer.Info.Reference) is { } source && (planned.Moves(source) || source.Length == 0 || planned.From.StartsWith(source + "/", StringComparison.Ordinal));
            var has = files.Any(planned.Moves);
            // One that waits to share again, after a restart, has done all it writes
            var completed = transfer.Info.IsCompleted() || transfer.Info is { Completed: not null, State: TransferStatus.Queued };
            if (!completed && (saves || reads || has))
            {
                inUse.Add(transfer.Info);
            }
            else if (saves || has)
            {
                affected.Add(new Affected(transfer, files));
                // Also one just starting to again, as after another move, which only its engine knows yet
                if (has && (transfer.Info.State is TransferStatus.Seeding or TransferStatus.Queued || transfer.EngineTransfer is { } live && live.Snapshot.State.IsRunning()))
                {
                    sharing.Add(transfer);
                }
            }
        }
        if (inUse.Count > 0)
        {
            throw new FilesInUseException($"{planned.From} is used by {inUse.Count} transfer(s) that aren't completed", inUse);
        }
        if (deleting && sharing.Count > 0)
        {
            throw new FilesInUseException($"{planned.From} is shared by {sharing.Count} transfer(s)", [.. sharing.Select(transfer => transfer.Info)]) { Sharing = true };
        }
        // Noted before anything moves, so that it's known whatever happens then
        foreach (var (transfer, _) in affected.Where(each => planned.ToLocation is { } to && !each.Transfer.Info.MovedTo.Contains(to)))
        {
            await transfers.ChangeDataAsync(transfer, transfer.Info with { MovedTo = [.. transfer.Info.MovedTo, planned.ToLocation!] }).ConfigureAwait(false);
        }
        foreach (var transfer in sharing)
        {
            transfer.Holds++;
            held.Add(transfer);
            if (transfer.EngineTransfer != null && transfer.Info.State != TransferStatus.Queued)
            {
                await transfer.EngineTransfer.PauseAsync(transfers.Shutdown).ConfigureAwait(false);
            }
        }
        return affected;
    }

    // What a transfer saved in a location, and what only its engine knows of
    private async Task<IReadOnlyList<string>> FilesOfAsync(ManagedTransfer transfer, string location)
    {
        var files = (await saved.OfAsync(transfer.Info.Id, transfers.Shutdown).ConfigureAwait(false)).Where(file => SavedFiles.LocationOf(file, transfer.Info) == location).Select(file => file.StoragePath).OfType<string>().ToList();
        if (transfer is { Engine: { } engine, EngineTransferId: { } engineTransferId } && transfer.Info.Destination is { IsAbsoluteUri: true, Scheme: StorageLocations.Scheme } destination && destination.Host == location)
        {
            files.AddRange(await engine.FilesOfAsync(transfer.Request, engineTransferId, transfers.Shutdown).ConfigureAwait(false));
        }
        return files;
    }

    private async Task FollowAsync(List<Affected> affected, ItemMove moved)
    {
        foreach (var (transfer, files) in affected.Where(each => transfers.All.Contains(each.Transfer)))
        {
            await FollowAsync(transfer, moved).ConfigureAwait(false);
            await transfers.ChangeDataAsync(transfer, Moved(transfer.Info, files, moved)).ConfigureAwait(false);
        }
    }

    // It's moved already: one transfer that couldn't follow mustn't keep the others from it
    private async Task<IReadOnlyDictionary<string, string>> FollowAsync(ManagedTransfer transfer, ItemMove moved)
    {
        try
        {
            return await saved.FollowAsync(transfer.Info, moved, transfers.Shutdown).ConfigureAwait(false);
        }
        catch (Exception ex) when (!transfers.Shutdown.IsCancellationRequested)
        {
            faulted(ex);
            return new Dictionary<string, string>();
        }
    }

    private async Task ReleaseAsync(List<ManagedTransfer> held)
    {
        foreach (var transfer in held)
        {
            transfer.Holds--;
        }
        foreach (var transfer in held.Where(transfer => transfer.Holds == 0 && transfers.All.Contains(transfer)))
        {
            if (transfer.Info.State == TransferStatus.Queued)
            {
                released();
            }
            // Unless the user paused it meanwhile
            else if (transfer.EngineTransfer != null && transfer.Info.State is TransferStatus.Seeding or TransferStatus.Completed)
            {
                try
                {
                    await transfer.EngineTransfer!.ResumeAsync(transfers.Shutdown).ConfigureAwait(false);
                }
                catch (Exception ex) when (!transfers.Shutdown.IsCancellationRequested)
                {
                    // The others go on
                    faulted(ex);
                }
            }
        }
    }

    // A transfer as it says where it saved after a move of some of its files
    private static TransferInfo Moved(TransferInfo transfer, IReadOnlyList<string> files, ItemMove move) => transfer with
    {
        Destination = move.Of(transfer.Destination),
        Progress = transfer.Progress with
        {
            Files = [.. transfer.Progress.Files.Select(file => files.Where(move.Moves).Select(path => move.Shown(file.Location, path)).FirstOrDefault(shown => shown != file.Location) is { } shown
                ? file with { Location = shown }
                : file)]
        }
    };

    /// <summary>A transfer with files in what moves, or that saved there, and those files by their paths in the location.</summary>
    internal sealed record Affected(ManagedTransfer Transfer, IReadOnlyList<string> Files);

    /// <summary>
    /// The transfers that share what a transfer moves, stopped until it's done, and those that saved it, which follow each file.
    /// </summary>
    public sealed class Hold : IAsyncDisposable
    {
        private readonly FileMoves _moves;
        private readonly ItemMove _planned;
        private readonly List<ManagedTransfer> _held;
        private readonly Dictionary<string, List<ManagedTransfer>> _byFile = new(StringComparer.Ordinal);
        private readonly List<ManagedTransfer> _affected;
        // What the transfers have to say of themselves once it's done: where their files are, by where they were
        private readonly Dictionary<ManagedTransfer, Dictionary<string, string>> _shown = [];
        private ItemMove? _whole;

        internal Hold(FileMoves moves, ItemMove planned, List<Affected> affected, List<ManagedTransfer> held)
        {
            (_moves, _planned, _held, _affected) = (moves, planned, held, [.. affected.Select(each => each.Transfer)]);
            foreach (var (transfer, files) in affected)
            {
                foreach (var file in files.Where(planned.Moves))
                {
                    if (!_byFile.TryGetValue(file, out var having))
                    {
                        _byFile[file] = having = [];
                    }
                    having.Add(transfer);
                }
            }
        }

        /// <summary>
        /// Has the transfers that saved a file find it where its copy is from now on, whatever becomes of the original. It can be
        /// told again, as after a restart.
        /// </summary>
        public async Task FollowAsync(string from, string to)
        {
            foreach (var transfer in _byFile.GetValueOrDefault(from) ?? [])
            {
                await FollowAsync(transfer, _planned with { From = from, To = to }).ConfigureAwait(false);
            }
        }

        /// <summary>
        /// Has the transfers that saved into the folder, or a file in it, find it where all of it is now.
        /// </summary>
        public async Task FollowAllAsync(string to)
        {
            _whole = _planned with { To = to };
            foreach (var transfer in _affected)
            {
                await FollowAsync(transfer, _whole).ConfigureAwait(false);
            }
        }

        // Without the manager's lock, as whoever stops the transfer that moves has it, and waits for the transfer
        private async Task FollowAsync(ManagedTransfer transfer, ItemMove move)
        {
            if (_moves.IsThere(transfer))
            {
                var shown = await _moves.FollowAsync(transfer, move).ConfigureAwait(false);
                if (!_shown.TryGetValue(transfer, out var all))
                {
                    _shown[transfer] = all = new Dictionary<string, string>(StringComparer.Ordinal);
                }
                foreach (var (was, now) in shown)
                {
                    all[was] = now;
                }
            }
        }

        /// <summary>Has the transfers say where their files are, and those that were stopped go on.</summary>
        public ValueTask DisposeAsync()
        {
            _moves.Finish(_held, _shown, _whole);
            return ValueTask.CompletedTask;
        }
    }

    private bool IsThere(ManagedTransfer transfer) => transfers.Find(transfer.Info.Id) != null;

    private void Finish(List<ManagedTransfer> held, Dictionary<ManagedTransfer, Dictionary<string, string>> shown, ItemMove? whole)
    {
        if (held.Count == 0 && shown.Count == 0)
        {
            return;
        }
        _ = Task.Run(async () =>
        {
            try
            {
                await transfers.UnderLockAsync(async () =>
                {
                    foreach (var (transfer, now) in shown.Where(each => transfers.All.Contains(each.Key)))
                    {
                        var info = transfer.Info with { Destination = whole?.Of(transfer.Info.Destination) ?? transfer.Info.Destination };
                        var files = info.Progress.Files.Select(file => file.Location is { } was && now.TryGetValue(was, out var at) ? file with { Location = at } : file);
                        await transfers.ChangeDataAsync(transfer, info with { Progress = info.Progress with { Files = [.. files] } }).ConfigureAwait(false);
                    }
                    await ReleaseAsync(held).ConfigureAwait(false);
                }, transfers.Shutdown).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (transfers.Shutdown.IsCancellationRequested)
            {
                // They go on after the next start
            }
        }, CancellationToken.None);
    }
}
