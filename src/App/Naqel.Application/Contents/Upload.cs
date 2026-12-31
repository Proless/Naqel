using System.IO.Pipelines;
using Naqel.Contracts;
using Naqel.Manager;
using Naqel.Storage;

namespace Naqel.Application;

/// <summary>
/// A file someone writes in a location through Naqel: what's written of it, and the storage's session that writes it, opened
/// when it's needed, so it goes on after a restart.
/// </summary>
/// <param name="kept">What's kept of it</param>
/// <param name="manager">Knows which files transfers write</param>
/// <param name="save">Keeps what changed</param>
/// <param name="time">The clock</param>
#pragma warning disable CA1001 // Its locks hold nothing the collector doesn't free
internal sealed class Upload(KeptUpload kept, Func<TransferManager> manager, Func<KeptUpload, Task> save, TimeProvider time)
#pragma warning restore CA1001
{
    // How often it's kept how far a part is
    private static readonly TimeSpan BetweenSaves = TimeSpan.FromSeconds(5);

    // Opening, completing and canceling it take turns, and so do parts as they begin
    private readonly SemaphoreSlim _turn = new(1, 1);
    private readonly SemaphoreSlim _saving = new(1, 1);
    private readonly Lock _lock = new();
    private readonly List<UploadPart> _parts = [];
    private KeptUpload _kept = kept;
    private Open? _open;
    private LocationItem? _completed;
    private bool _isGone;

    public string Id => _kept.Id;

    public string Location => _kept.Location;

    public string Path => _kept.Path;

    /// <summary>Whether its file has its name.</summary>
    public bool IsCompleted => Volatile.Read(ref _completed) != null;

    /// <summary>Whether nobody has written to it since <paramref name="before"/>.</summary>
    public bool IsUnusedSince(DateTimeOffset before)
    {
        lock (_lock)
        {
            return _parts.Count == 0 && _kept.LastUsed < before;
        }
    }

    public LocationUpload About
    {
        get
        {
            lock (_lock)
            {
                var kept = WithParts();
                return new LocationUpload(kept.Id, kept.Path, kept.Length) { AnyOrder = kept.AnyOrder, Written = kept.Written };
            }
        }
    }

    /// <summary>Opens the storage's session for a file that's to be written, which says whether it can be.</summary>
    /// <exception cref="NaqelException">Something else writes the file</exception>
    /// <exception cref="TransferException">The storage can't write it</exception>
    public Task BeginAsync(IStorage storage, CancellationToken cancellationToken) => InTurnAsync(async () =>
    {
        await OpenAsync(storage, cancellationToken).ConfigureAwait(false);
        return true;
    }, cancellationToken);

    /// <summary>Writes a part of it, as far as it comes.</summary>
    public async Task WriteAsync(IStorage storage, long offset, Stream content, CancellationToken cancellationToken)
    {
        if (offset < 0 || offset > _kept.Length)
        {
            throw Errors.Invalid("locations.uploadTooLong", ("path", Path), ("length", _kept.Length));
        }
        var (open, part) = await InTurnAsync(async () =>
        {
            if (IsCompleted)
            {
                throw OffsetError(_kept.Length);
            }
            var open = await OpenAsync(storage, cancellationToken).ConfigureAwait(false);
            // Whoever sends what one that's still written has reached doesn't wait for that any more
            await StopAsync(part => open.Pipe != null || part.Offset <= offset && offset <= part.Offset + part.Count).ConfigureAwait(false);
            if (open.Pipe != null && offset > open.Position)
            {
                throw OffsetError(open.Position);
            }
            var part = new UploadPart(content, offset, _kept.Length - offset, cancellationToken);
            lock (_lock)
            {
                _parts.Add(part);
            }
            return (open, part);
        }, cancellationToken).ConfigureAwait(false);

        var saved = time.GetTimestamp();
        async ValueTask ReadAsync()
        {
            if (open.Pipe == null && time.GetElapsedTime(saved) > BetweenSaves)
            {
                saved = time.GetTimestamp();
                await SaveAsync().ConfigureAwait(false);
            }
        }
        part.Reading = ReadAsync;
        var isBroken = false;
        try
        {
            if (open.Pipe != null)
            {
                await open.SendAsync(part).ConfigureAwait(false);
            }
            else
            {
                await open.Session.WritePartAsync(new ByteRange(offset, _kept.Length - offset), part, part.Writing).ConfigureAwait(false);
                part.IsKept = true;
            }
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw ErrorMessages.Create(NaqelErrorCode.Failed, "locations.uploadInterrupted", ex);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            isBroken = open.Pipe != null;
            throw;
        }
        finally
        {
            lock (_lock)
            {
                _kept = _kept with { LastUsed = time.GetUtcNow(), Written = _open == open ? With(_kept.Written, KeptOf(open, part)) : _kept.Written };
                _parts.Remove(part);
            }
            part.End();
            if (isBroken)
            {
                await BeginAnewAsync(open).ConfigureAwait(false);
            }
            await SaveAsync().ConfigureAwait(false);
        }
        cancellationToken.ThrowIfCancellationRequested();
        if (part.IsTooLong)
        {
            throw Errors.Invalid("locations.uploadTooLong", ("path", Path), ("length", _kept.Length));
        }
        if (part is { Failure: { } failure, IsStopped: false })
        {
            throw ErrorMessages.Create(NaqelErrorCode.Failed, "locations.uploadInterrupted", failure);
        }
    }

    // A server that takes a file whole has none of it once a part of it failed
    private async Task BeginAnewAsync(Open failed)
    {
        await _turn.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_open == failed)
            {
                await CloseAsync(discard: true).ConfigureAwait(false);
            }
        }
        finally
        {
            _turn.Release();
        }
    }

    /// <summary>Gives the file its name.</summary>
    /// <param name="storage">The location's storage</param>
    /// <param name="describe">Says what the file at a path is</param>
    /// <param name="cancellationToken">Stops waiting to begin</param>
    public Task<LocationItem> CompleteAsync(IStorage storage, Func<string, Task<LocationItem>> describe, CancellationToken cancellationToken) => InTurnAsync(async () =>
    {
        if (_completed is { } before)
        {
            return before;
        }
        var open = await OpenAsync(storage, cancellationToken).ConfigureAwait(false);
        await StopAsync(_ => true).ConfigureAwait(false);
        if (_kept.Length > 0 && !(_kept.Written is [{ Offset: 0 } whole] && whole.Length == _kept.Length))
        {
            throw ErrorMessages.Create(NaqelErrorCode.InvalidState, "locations.uploadIncomplete", ("path", Path));
        }
        // From here on it isn't stopped by whoever asked, as a server may do it all the same
        try
        {
            await open.EndAsync().ConfigureAwait(false);
            await open.Session.CompleteAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is TransferException { Kind: TransferErrorKind.Integrity } || open.Pipe != null && ex is not TransferException { Kind: TransferErrorKind.AlreadyExists })
        {
            // What's there isn't what was written
            await CloseAsync(discard: true).ConfigureAwait(false);
            await SaveAsync().ConfigureAwait(false);
            throw;
        }
        var item = await describe(open.Session.Metadata.GetValueOrDefault(StorageMetadata.Path) ?? Path).ConfigureAwait(false);
        await CloseAsync(discard: false).ConfigureAwait(false);
        await ForgetAsync(() => Volatile.Write(ref _completed, item)).ConfigureAwait(false);
        return item;
    }, cancellationToken);

    /// <summary>Stops writing it and deletes what's written, but not a file that has its name.</summary>
    /// <param name="storage">The location's storage, or <c>null</c> where it's gone</param>
    /// <param name="cancellationToken">Stops waiting to begin</param>
    public Task DiscardAsync(IStorage? storage, CancellationToken cancellationToken) => InTurnAsync(async () =>
    {
        await StopAsync(_ => true).ConfigureAwait(false);
        if (_open == null && !IsCompleted && storage != null)
        {
            await DeletePartialAsync(storage, cancellationToken).ConfigureAwait(false);
        }
        await CloseAsync(discard: true).ConfigureAwait(false);
        await ForgetAsync(() => _isGone = true).ConfigureAwait(false);
        return true;
    }, cancellationToken);

    /// <summary>Lets go of it as Naqel stops, with what's written kept to go on with, or to delete before it begins anew.</summary>
    public Task ReleaseAsync() => InTurnAsync(async () =>
    {
        await StopAsync(_ => true).ConfigureAwait(false);
        await SaveAsync().ConfigureAwait(false);
        await CloseAsync(discard: false).ConfigureAwait(false);
        _isGone = true;
        return true;
    }, CancellationToken.None);

    private async Task<T> InTurnAsync<T>(Func<Task<T>> action, CancellationToken cancellationToken)
    {
        await _turn.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return _isGone ? throw LocationUploads.NotFound(Id) : await action().ConfigureAwait(false);
        }
        finally
        {
            _turn.Release();
        }
    }

    private async Task<Open> OpenAsync(IStorage storage, CancellationToken cancellationToken)
    {
        if (_open is { } open)
        {
            if (open.Storage == storage || open.Pipe != null || _parts.Count > 0)
            {
                return open;
            }
            // The location changed, such as to another password
            await CloseAsync(discard: false).ConfigureAwait(false);
        }
        var link = StorageLocations.UriOf(Location, Path, folder: false);
        var about = new SourceInfo { Length = _kept.Length, Name = Path[(Path.LastIndexOf('/') + 1)..] };
        var (target, claim) = await manager().TryClaimFileAsync(link, new StorageTarget(storage, Path, _kept.Mode, storage.OpenWrite(Path, _kept.Mode, about)), about, cancellationToken).ConfigureAwait(false)
            ?? throw ErrorMessages.Create(NaqelErrorCode.InvalidState, "locations.beingWritten", ("path", Path));
        try
        {
            var session = _kept is { AnyOrder: true, ResumeToken: { } token } ? await ReopenAsync(target, about, token, cancellationToken).ConfigureAwait(false) : null;
            if (session == null)
            {
                await DeletePartialAsync(storage, cancellationToken).ConfigureAwait(false);
                session = await target.OpenAsync(new TargetOpenRequest(about), cancellationToken).ConfigureAwait(false);
                lock (_lock)
                {
                    _kept = _kept with
                    {
                        Path = (target as StorageTarget)?.Path ?? Path,
                        Written = [],
                        ResumeToken = session.ResumeToken,
                        PartialPath = session.Metadata.GetValueOrDefault(StorageMetadata.PartialPath),
                        AnyOrder = target.Capabilities is { Resumable: true, ParallelParts: true, SplittableParts: true, ResumableParts: true } && session.ResumeToken != null
                    };
                }
            }
            open = new Open(storage, session, claim, _kept.AnyOrder ? null : new Pipe(new PipeOptions(pauseWriterThreshold: 1 << 20, resumeWriterThreshold: 1 << 19, useSynchronizationContext: false)));
        }
        catch
        {
            claim?.Dispose();
            throw;
        }
        _open = open;
        await SaveAsync().ConfigureAwait(false);
        return open;
    }

    // Goes on with what's written, or null where that's gone, so it begins anew
    private static async Task<ITargetSession?> ReopenAsync(ITransferTarget target, SourceInfo about, string token, CancellationToken cancellationToken)
    {
        try
        {
            return await target.OpenAsync(new TargetOpenRequest(about, token), cancellationToken).ConfigureAwait(false);
        }
        catch (TransferException ex) when (ex.Kind == TransferErrorKind.NotFound)
        {
            return null;
        }
    }

    private async Task CloseAsync(bool discard)
    {
        if (_open is not { } open)
        {
            return;
        }
        _open = null;
        try
        {
            await open.StopAsync().ConfigureAwait(false);
            if (discard)
            {
                lock (_lock)
                {
                    _kept = _kept with { Written = [] };
                }
                await open.Session.AbortAsync(CancellationToken.None).ConfigureAwait(false);
            }
        }
        catch (TransferException ex)
        {
            // Its partial file is deleted before it begins anew, and else stays where nothing shows it
            System.Diagnostics.Trace.TraceWarning($"What was written of {Path} in {Location} couldn't be deleted: {ex.Message}");
        }
        finally
        {
            await open.DisposeAsync().ConfigureAwait(false);
        }
    }

    private async Task DeletePartialAsync(IStorage storage, CancellationToken cancellationToken)
    {
        // Nothing shows it, so it isn't looked for; one that's gone already is deleted too
        if (_kept.PartialPath is { } partial && storage is IStorageDelete deletes)
        {
            await deletes.DeleteAsync(new StorageItem(partial, partial[(partial.LastIndexOf('/') + 1)..], IsFolder: false), cancellationToken).ConfigureAwait(false);
        }
    }

    // Ends those that are written and wanted no more, and waits until what arrived of them is kept
    private async Task StopAsync(Func<UploadPart, bool> which)
    {
        List<UploadPart> parts;
        lock (_lock)
        {
            parts = [.. _parts.Where(which)];
        }
        foreach (var part in parts)
        {
            await part.StopAsync().ConfigureAwait(false);
        }
    }

    // Once nothing is being kept, so nothing is any more after it
    private async Task ForgetAsync(Action forget)
    {
        await _saving.WaitAsync().ConfigureAwait(false);
        forget();
        _saving.Release();
    }

    private async Task SaveAsync()
    {
        await _saving.WaitAsync().ConfigureAwait(false);
        try
        {
            KeptUpload now;
            lock (_lock)
            {
                now = WithParts();
            }
            if (!_isGone && !IsCompleted)
            {
                await save(now).ConfigureAwait(false);
            }
        }
        finally
        {
            _saving.Release();
        }
    }

    // With what's kept already of the parts that are still written
    private KeptUpload WithParts() => _open is { } open ? _kept with { Written = _parts.Aggregate(_kept.Written, (written, part) => With(written, KeptOf(open, part))) } : _kept;

    // What the storage has for good of a part: all it was given once it's done, and until then what it says, or what it was
    // given before it asked for more
    private static ContentRange KeptOf(Open open, UploadPart part) => new(part.Offset, open.Pipe != null ? open.Position - part.Offset
        : part.IsKept ? part.Count
        : Math.Min(part.Count, open.Session switch
        {
            IDurableSession durable => Math.Max(0, durable.DurableFrom(part.Offset)),
            IAcknowledgingSession acknowledging => Math.Max(0, acknowledging.Kept(part.Offset)),
            _ => part.Written
        }));

    /// <summary>What's written with <paramref name="more"/>, in order, those that touch as one.</summary>
    internal static IReadOnlyList<ContentRange> With(IReadOnlyList<ContentRange> written, ContentRange more)
    {
        if (more.Length <= 0)
        {
            return written;
        }
        var all = new List<ContentRange>();
        foreach (var range in written.Append(more).OrderBy(range => range.Offset))
        {
            if (all.Count > 0 && all[^1] is var last && range.Offset <= last.Offset + last.Length)
            {
                all[^1] = last with { Length = Math.Max(last.Length, range.Offset + range.Length - last.Offset) };
            }
            else
            {
                all.Add(range);
            }
        }
        return all;
    }

    private NaqelException OffsetError(long position) =>
        ErrorMessages.Create(NaqelErrorCode.InvalidState, "locations.uploadOffset", ("path", Path), ("offset", position));

    /// <summary>
    /// The storage's session that writes it. One that only takes a file whole, from start to end, writes what comes through a
    /// pipe, so parts that come one after another are one to it.
    /// </summary>
    private sealed class Open : IAsyncDisposable
    {
        private readonly CancellationTokenSource _stopping = new();
        private readonly Task _writing = Task.CompletedTask;

        public Open(IStorage storage, ITargetSession session, IDisposable? claim, Pipe? pipe)
        {
            (Storage, Session, Claim, Pipe) = (storage, session, claim, pipe);
            if (pipe != null)
            {
                _writing = WriteAsync(session, pipe.Reader, _stopping.Token);
            }
        }

        public IStorage Storage { get; }

        public ITargetSession Session { get; }

        public IDisposable? Claim { get; }

        public Pipe? Pipe { get; }

        /// <summary>How much was sent through the pipe.</summary>
        public long Position { get; private set; }

        /// <summary>Sends what a part has that wasn't sent yet.</summary>
        public async Task SendAsync(UploadPart part)
        {
            for (var position = part.Offset; ;)
            {
                var buffer = Pipe!.Writer.GetMemory(TargetOpenRequest.DefaultBufferSize);
                var read = await part.ReadAsync(buffer, part.Writing).ConfigureAwait(false);
                if (read == 0)
                {
                    return;
                }
                var sent = (int)Math.Clamp(Position - position, 0, read);
                position += read;
                if (sent > 0)
                {
                    buffer[sent..read].CopyTo(buffer);
                }
                Pipe.Writer.Advance(read - sent);
                Position += read - sent;
                if ((await Pipe.Writer.FlushAsync(part.Writing).ConfigureAwait(false)).IsCompleted)
                {
                    // The server ended it before it had everything, and says why
                    await _writing.ConfigureAwait(false);
                    throw new TransferException("The server ended the upload before it was complete", TransferErrorKind.Protocol, side: TransferSide.Target);
                }
            }
        }

        /// <summary>Waits until the server has all of it.</summary>
        public async Task EndAsync()
        {
            if (Pipe != null)
            {
                await Pipe.Writer.CompleteAsync().ConfigureAwait(false);
                await _writing.ConfigureAwait(false);
            }
        }

        /// <summary>Has the server not wait for more.</summary>
        public async Task StopAsync()
        {
            await _stopping.CancelAsync().ConfigureAwait(false);
            try
            {
                await _writing.ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is OperationCanceledException or TransferException or IOException)
            {
                // It isn't wanted any more
            }
        }

        public async ValueTask DisposeAsync()
        {
            await Session.DisposeAsync().ConfigureAwait(false);
            Claim?.Dispose();
            _stopping.Dispose();
        }

        private static async Task WriteAsync(ITargetSession session, PipeReader content, CancellationToken cancellationToken)
        {
            try
            {
                await session.WritePartAsync(ByteRange.All, content.AsStream(leaveOpen: true), cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                // So nobody waits to send it more
                await content.CompleteAsync().ConfigureAwait(false);
            }
        }
    }
}

/// <summary>
/// What's kept of an upload, to go on with it after a restart.
/// </summary>
internal sealed record KeptUpload(string Id, string Location, string Path, long Length, WriteMode Mode, DateTimeOffset LastUsed)
{
    /// <summary>What the storage goes on with it by.</summary>
    public string? ResumeToken { get; init; }

    /// <summary>The file it's written into until it's whole.</summary>
    public string? PartialPath { get; init; }

    public bool AnyOrder { get; init; }

    public IReadOnlyList<ContentRange> Written { get; init; } = [];
}
