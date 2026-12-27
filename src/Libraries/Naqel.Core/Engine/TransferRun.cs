using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace Naqel.Engine;

/// <summary>
/// One run of a transfer: describes the content, plans or continues its parts, has <see cref="PartRunner"/> move
/// them, verifies the result and commits the target. It owns the target session and records how the run ended.
/// </summary>
internal sealed class TransferRun
{
    private readonly ITransferSource _source;
    private readonly ITransferTarget _target;
    private readonly TargetCapabilities _capabilities;
    private readonly TransferOptions _options;
    private readonly IProgress<TransferProgress>? _progress;
    private readonly ICheckpointStore? _store;
    private readonly RunState _state;
    private readonly PartRunner _runner;
    private TransferCheckpoint? _resumeFrom;
    private bool _resumesStored;
    private ITargetSession? _session;
    private string? _location;
    private IReadOnlyDictionary<string, string> _metadata = ReadOnlyDictionary<string, string>.Empty;
    private Exception? _callerFailure;
    // Whether the target may copy the content by itself, until that came to nothing
    private bool _copies;
    private readonly ConnectionGate _gate = new(1);
    private int _requestedConnections;

    public TransferRun(ITransferSource source, ITransferTarget target, TransferOptions options, BandwidthLimiter[] limiters,
        IProgress<TransferProgress>? progress, TransferCheckpoint? resumeFrom, ICheckpointStore? store)
    {
        _source = source;
        _target = target;
        _capabilities = target.Capabilities ?? throw new ArgumentException("The target didn't report its capabilities", nameof(target));
        _options = options;
        _progress = progress;
        _resumeFrom = resumeFrom;
        _store = store;
        _state = new RunState(options, _capabilities, new TagList
        {
            { Telemetry.SourceType, source.GetType().Name },
            { Telemetry.TargetType, target.GetType().Name }
        });
        _requestedConnections = options.MaxConnections;
        // What's to be compared with what passed has to pass, and so has what a limit of the transfer's own, its first, is to slow down
        _copies = !(options.ReadBack && _capabilities.Verifiable) && (options.ExpectedChecksum == null || _capabilities.Verifiable) && limiters is not [{ BytesPerSecond: > 0 }, ..] &&
            target is ICopyingTarget copying && copying.CanCopy(source);
        _runner = new PartRunner(source, options, _capabilities, limiters, _state, EnsureSessionAsync);
    }

    private int RequestedConnections => Volatile.Read(ref _requestedConnections);

    /// <summary>
    /// Changes how many parts may run at once, also while the transfer runs: more start waiting parts at once, fewer let
    /// running parts finish and start no new ones until fewer run. A source's own limit still applies.
    /// </summary>
    public void SetMaxConnections(int maxConnections)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxConnections);
        Volatile.Write(ref _requestedConnections, maxConnections);
        UpdateGate();
    }

    // The setting and the source's limit can both change, from different threads; the lock keeps the gate from
    // ending up with a limit computed from a stale one
    private void UpdateGate()
    {
        lock (_gate)
        {
            _gate.Limit = Math.Min(RequestedConnections, _state.Info?.MaxConnections ?? int.MaxValue);
        }
    }

    /// <summary>
    /// What the target has kept so far, or <c>null</c> when the transfer can't be continued later. Safe to call while
    /// the transfer runs.
    /// </summary>
    public TransferCheckpoint? GetCheckpoint() => _state.GetCheckpoint();

    public async Task<TransferResult> RunAsync(CancellationToken cancellationToken)
    {
        using var activity = Telemetry.Source.StartActivity("naqel.transfer");
        activity?.SetTag(Telemetry.SourceType, _source.GetType().Name);
        activity?.SetTag(Telemetry.TargetType, _target.GetType().Name);
        activity?.SetTag("naqel.max_connections", RequestedConnections);
        Telemetry.Active.Add(1, _state.Tags);

        CheckpointKeeper? keeper = null;
        var outcome = "failed";
        Exception? error = null;
        try
        {
            if (_store != null)
            {
                // An explicit checkpoint wins over a stored one; a store that can't load means starting over
                keeper = new CheckpointKeeper(_store, _options.CheckpointInterval, _options.ResponseTimeout, GetCheckpoint);
                if (_resumeFrom == null)
                {
                    _resumeFrom = await keeper.LoadAsync(cancellationToken).ConfigureAwait(false);
                    _resumesStored = _resumeFrom != null;
                }
                keeper.Start();
            }

            TransferResult result;
            try
            {
                result = await RunCoreAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (TransferException ex) when (ex is not TransferFailedException)
            {
                // Errors the engine raises itself, such as a failed length check, end the transfer the same way
                throw new TransferFailedException(ex, ex.Side);
            }
            outcome = "completed";
            return result;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            outcome = "canceled";
            throw;
        }
        catch (Exception ex)
        {
            error = ex;
            throw;
        }
        finally
        {
            if (keeper != null)
            {
                await keeper.FinishAsync(_state.Completed).ConfigureAwait(false);
                if (keeper.LastError is { } storeError)
                {
                    activity?.AddEvent(new ActivityEvent("naqel.checkpoint.error", tags: new ActivityTagsCollection
                    {
                        ["exception.type"] = storeError.GetType().FullName,
                        ["exception.message"] = storeError.Message
                    }));
                }
                keeper.Dispose();
            }
            RecordOutcome(activity, outcome, error);
        }
    }

    /// <summary>
    /// Finishes the transfer's activity and metrics with how it ended.
    /// </summary>
    private void RecordOutcome(Activity? activity, string outcome, Exception? error)
    {
        var tags = _state.Tags;
        tags.Add(Telemetry.Outcome, outcome);
        var failure = error as TransferException;
        if (failure != null)
        {
            tags.Add(Telemetry.ErrorType, failure.Kind.ToString());
        }
        else if (error != null)
        {
            tags.Add(Telemetry.ErrorType, error.GetType().FullName);
        }

        Telemetry.Active.Add(-1, _state.Tags);
        Telemetry.Transfers.Add(1, tags);
        Telemetry.Duration.Record(_state.Clock.Elapsed.TotalSeconds, tags);

        if (activity == null)
        {
            return;
        }
        activity.SetTag(Telemetry.Outcome, outcome);
        activity.SetTag("naqel.bytes", _state.Transferred);
        activity.SetTag("naqel.resumed", _state.Resumed);
        activity.SetTag("naqel.parts", _state.TotalParts);
        activity.SetTag("naqel.retries", _state.Retries);
        if (failure != null)
        {
            activity.SetTag(Telemetry.ErrorType, failure.Kind.ToString());
            activity.SetTag(Telemetry.ErrorSide, failure.Side.ToString());
            activity.SetTag(Telemetry.ErrorTransient, failure.IsTransient);
        }
        else if (error != null)
        {
            activity.SetTag(Telemetry.ErrorType, error.GetType().FullName);
        }
        if (error != null)
        {
            activity.SetStatus(ActivityStatusCode.Error, error.Message);
        }
        else if (outcome == "completed")
        {
            activity.SetStatus(ActivityStatusCode.Ok);
        }
    }

    private async Task<TransferResult> RunCoreAsync(CancellationToken cancellationToken)
    {
        using var transfer = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        using var reporter = _progress == null ? null : new ProgressReporter(_progress, _options.ProgressInterval, _state.Snapshot, _state.UnshownRetry);

        _state.Clock.Start();
        reporter?.Start(ex =>
        {
            // The caller's progress handler failed: stop the transfer and surface that exception as it is
            Interlocked.CompareExchange(ref _callerFailure, ex, null);
            PartRunner.CancelQuietly(transfer);
        });

        try
        {
            try
            {
                await RunWithRestartAsync(transfer.Token).ConfigureAwait(false);
            }
            catch (Exception ex) when (Volatile.Read(ref _callerFailure) == null)
            {
                _state.Failure = ex;
                _state.State = cancellationToken.IsCancellationRequested ? TransferState.Canceled : TransferState.Failed;
                await StopReportingAsync(reporter, final: true).ConfigureAwait(false);
                throw;
            }
            await StopReportingAsync(reporter, final: false).ConfigureAwait(false);

            ThrowIfCallerFailed();
            // The final report of a successful transfer is the caller's to fail, like any other report
            reporter?.ReportNow();
            return new TransferResult(_state.Info!, _state.Transferred, _state.Resumed, _state.Clock.Elapsed, _state.TotalParts, _state.Retries, _state.Verified,
                _location, _metadata, _state.SingleConnectionReason, _state.Blocks != null);
        }
        catch (Exception) when (Volatile.Read(ref _callerFailure) != null)
        {
            ThrowIfCallerFailed();
            throw;
        }
        catch (OperationCanceledException ex) when (cancellationToken.IsCancellationRequested && ex.CancellationToken != cancellationToken)
        {
            throw new OperationCanceledException("The transfer was canceled", ex, cancellationToken);
        }
        finally
        {
            await CloseSessionAsync().ConfigureAwait(false);
            _state.ResetHash();
        }
    }

    /// <summary>
    /// Stops the timed reports. For a transfer that failed or was canceled, it also sends the final report, and a
    /// handler that fails on it can't replace the error the transfer ended with.
    /// </summary>
    private async Task StopReportingAsync(ProgressReporter? reporter, bool final)
    {
        if (reporter != null)
        {
            await reporter.StopAsync().ConfigureAwait(false);
        }
        _state.Clock.Stop();
        if (final && reporter != null && Volatile.Read(ref _callerFailure) == null)
        {
            try
            {
                reporter.ReportNow();
            }
            catch (Exception)
            {
                // The transfer already ended with the error that matters
            }
        }
    }

    private async Task RunWithRestartAsync(CancellationToken token)
    {
        for (var restarted = false; ;)
        {
            try
            {
                // A checkpoint only applies to the first run: after a restart the content is new
                await RunOnceAsync(_resumeFrom, token).ConfigureAwait(false);
                return;
            }
            catch (TransferException ex) when (!restarted && !token.IsCancellationRequested &&
                (ex.Kind == TransferErrorKind.SourceChanged || ex is TransferFailedException { Error: StartOverException }))
            {
                // What was written belongs to the old content or isn't whole, or the session can't take again what it
                // acknowledged: discard it and start over with a new one, once
                Activity.Current?.AddEvent(new ActivityEvent("naqel.restart", tags: new ActivityTagsCollection { ["exception.message"] = ex.Message }));
                await DiscardSessionAsync().ConfigureAwait(false);
                _state.Restart();
                // What came of a copy the target made is no reason not to start over once more
                restarted = !_copies;
                _copies = false;
                _resumeFrom = null;
            }
            catch (TransferFailedException ex) when (ex.Error is StartOverException)
            {
                // Already started over once: fail with what made the part need a new session
                static TransferException Cause(TransferException error) => error is StartOverException start ? (TransferException)start.InnerException! : error;
                var parts = ex.PartFailures.Select(part => new PartFailure(part.Part, Cause(part.Error), part.Side, part.Attempts)).ToArray();
                throw new TransferFailedException(Cause(ex.Error), ex.Side, parts);
            }
        }
    }

    private async Task RunOnceAsync(TransferCheckpoint? checkpoint, CancellationToken token)
    {
        _state.State = TransferState.Preparing;
        _state.ResetHash();

        // A required checksum the target can't read back is verified by hashing one connection's bytes as they pass,
        // which only works from the first byte: no parallel parts, no resuming
        var hashWhileStreaming = _options.ExpectedChecksum != null && !_capabilities.Verifiable;
        if (hashWhileStreaming)
        {
            checkpoint = null;
        }

        List<PartRun>? parts = null;
        var reason = SingleConnectionReason.None;
        var connections = 1;
        if (checkpoint != null || _copies || (!hashWhileStreaming && RequestedConnections > 1 && _capabilities.ParallelParts))
        {
            var info = await _runner.RetryAsync(TransferSide.Source, t => _runner.WithResponseTimeoutAsync(TransferSide.Source, _source.GetInfoAsync, t), token).ConfigureAwait(false);
            _state.SetInfo(info);
            // The source may allow fewer connections than asked for, such as one for a file host's free account
            connections = Math.Min(RequestedConnections, info.MaxConnections ?? int.MaxValue);
            if (checkpoint != null)
            {
                parts = await TryContinueAsync(checkpoint, info, token).ConfigureAwait(false);
                if (_copies && parts is [{ Done: false } rest] && info.Length > 0)
                {
                    rest.Copies = true;
                }
                reason = parts?.Count == 1 ? SingleConnectionReason.ContinuedCheckpoint : SingleConnectionReason.None;
            }
            if (parts == null)
            {
                // Parts of content without a version could come from different versions and be spliced together
                var planOptions = _state.CanCombine(info) ? _options with { MaxConnections = connections } : _options with { MaxConnections = 1 };
                parts = PartPlanner.Plan(info.Length, info.SupportsRanges, _capabilities, planOptions, out reason)
                    .Select(range => new PartRun(range, range.IsAll ? info.Length : range.Length))
                    .ToList();
                if (reason == SingleConnectionReason.NotRequested && !_state.CanCombine(info))
                {
                    reason = SingleConnectionReason.NoVersion;
                }
                else if (reason == SingleConnectionReason.NotRequested && RequestedConnections > 1)
                {
                    reason = SingleConnectionReason.SourceLimit;
                }
                if (_copies && info.Length is > 0 and long whole && _capabilities.MaxPartSize == null)
                {
                    // Whatever the target doesn't copy is split among the connections as they come free
                    parts = parts.Count == 1 ? parts : [new PartRun(new ByteRange(0, whole), whole)];
                    parts[0].Copies = true;
                }
                await OpenSessionAsync(new TargetOpenRequest(info, bufferSize: _options.BufferSize), token).ConfigureAwait(false);
            }
        }
        else
        {
            // One connection: the first read describes the content, which saves a request, and the part opens the
            // target once it has
            parts = [new(ByteRange.All, null)];
            reason = RequestedConnections == 1 ? SingleConnectionReason.NotRequested
                : !_capabilities.ParallelParts ? SingleConnectionReason.TargetTakesOnePart
                : SingleConnectionReason.ChecksumHashedWhileStreaming;
        }

        _state.SingleConnectionReason = reason;
        Activity.Current?.SetTag("naqel.single_connection_reason", reason == SingleConnectionReason.None ? null : reason.ToString());
        _state.SetParts(parts);
        _state.State = TransferState.Transferring;
        UpdateGate();
        await _runner.RunAsync(parts, _gate, token).ConfigureAwait(false);
        if (parts is [{ Copies: true }])
        {
            _state.SingleConnectionReason = SingleConnectionReason.CopiedByTarget;
        }

        var transferred = _state.Transferred;
        if (_state.Info!.Length is long length && transferred != length)
        {
            throw new TransferException($"Transferred {transferred} bytes, but the source reported {length}", TransferErrorKind.Integrity, side: TransferSide.Engine);
        }

        var passed = _state.TakeHash();
        _state.ResetHash();
        if (_state.Blocks is { } blocks)
        {
            await ReadBackAsync(blocks, transferred, token).ConfigureAwait(false);
        }
        await VerifyChecksumAsync(passed, transferred, token).ConfigureAwait(false);

        _state.State = TransferState.Completing;
        try
        {
            await _runner.RetryAsync(TransferSide.Target, t => _runner.WithResponseTimeoutAsync(TransferSide.Target, _session!.CompleteAsync, t), token).ConfigureAwait(false);
        }
        catch (TransferFailedException ex) when (ex.Error.Kind == TransferErrorKind.Integrity)
        {
            // What the target has isn't what it was given, such as after a server lost some of it: nothing to go on from
            await DiscardSessionAsync().ConfigureAwait(false);
            throw _state.Info!.IsRepeatable && _capabilities.RepeatableWrites ? new TransferFailedException(new StartOverException(ex.Error), ex.Side) : ex;
        }
        _location = _session!.Location;
        _metadata = _session!.Metadata ?? ReadOnlyDictionary<string, string>.Empty;
        _state.Completed = true;
        _state.State = TransferState.Completed;
    }

    /// <summary>
    /// Continues the transfer a checkpoint describes, or returns <c>null</c> to start over when the source is other
    /// content, the content changed, the source can't continue it, or the target lost the partial data.
    /// </summary>
    private async Task<List<PartRun>?> TryContinueAsync(TransferCheckpoint checkpoint, SourceInfo info, CancellationToken token)
    {
        if (!_state.CanContinue(checkpoint, info))
        {
            if (_resumesStored)
            {
                await DiscardAsync(checkpoint, info, token).ConfigureAwait(false);
            }
            return null;
        }

        try
        {
            await OpenSessionAsync(new TargetOpenRequest(info, checkpoint.ResumeToken, _options.BufferSize), token).ConfigureAwait(false);
        }
        catch (TransferException ex) when (ex.Kind is TransferErrorKind.NotFound or TransferErrorKind.Expired)
        {
            // The partial data is gone, or the session that held it expired, such as an upload session the server forgot
            return null;
        }
        return _state.ContinueFrom(checkpoint);
    }

    /// <summary>
    /// Discards what the target kept for a stored checkpoint that can't be continued: this run's takes its place in the
    /// store, so nothing would find it again. A checkpoint the caller passed is still the caller's.
    /// </summary>
    private async Task DiscardAsync(TransferCheckpoint checkpoint, SourceInfo info, CancellationToken token)
    {
        if (!_capabilities.Resumable || checkpoint.ResumeToken == null)
        {
            return;
        }
        ITargetSession session;
        try
        {
            session = await _runner.WithResponseTimeoutAsync(TransferSide.Target, t => _target.OpenAsync(new TargetOpenRequest(info, checkpoint.ResumeToken, _options.BufferSize), t), token).ConfigureAwait(false);
        }
        catch (Exception) when (!token.IsCancellationRequested)
        {
            // It's gone already, or it stays: starting over doesn't need it
            return;
        }
        await AbortQuietlyAsync(session).ConfigureAwait(false);
        await DisposeQuietlyAsync(session).ConfigureAwait(false);
    }

    /// <summary>
    /// Compares what the target has with what passed, block by block, and transfers those that differ again, once, where the
    /// target takes any range, or else starts over.
    /// </summary>
    private async Task ReadBackAsync(BlockHashes blocks, long length, CancellationToken token)
    {
        var right = new HashSet<CheckpointHash>();
        for (var again = false; ; again = true)
        {
            var unknown = blocks.All.Where(block => !right.Contains(block)).ToList();
            _state.ReadBack = Math.Max(0, length - unknown.Sum(block => block.Range.Length!.Value));
            _state.State = TransferState.Verifying;
            var differing = await FindDifferencesAsync(unknown, token).ConfigureAwait(false);
            if (differing.Count == 0)
            {
                return;
            }

            var error = new TransferException($"What was written differs from what was transferred, from byte {differing[0].Range.Start} on", TransferErrorKind.Integrity, side: TransferSide.Target);
            Activity.Current?.AddEvent(new ActivityEvent("naqel.differs", tags: new ActivityTagsCollection { ["exception.message"] = error.Message }));
            var takesAnyRange = _capabilities is { ParallelParts: true, SplittableParts: true, RepeatableWrites: true };
            if (again || !takesAnyRange || !_state.CanResumePart())
            {
                await DiscardSessionAsync().ConfigureAwait(false);
                throw !again && _state.Info!.IsRepeatable && _capabilities.RepeatableWrites ? new TransferFailedException(new StartOverException(error), TransferSide.Target) : error;
            }

            right.UnionWith(blocks.All.Except(differing));
            var parts = _state.Reopen(differing, length);
            _state.State = TransferState.Transferring;
            await _runner.RunAsync(parts, _gate, token).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Reads blocks back from the target, over as many connections as the transfer may use, and returns those that aren't
    /// what passed, by where they start.
    /// </summary>
    private async Task<List<CheckpointHash>> FindDifferencesAsync(List<CheckpointHash> blocks, CancellationToken token)
    {
        var readers = Math.Max(1, Math.Min(_capabilities.ParallelParts ? RequestedConnections : 1, blocks.Count));
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(token);
        Exception? failure = null;

        async Task<List<CheckpointHash>> CompareAsync(int from, int to)
        {
            var differing = new List<CheckpointHash>();
            using var reader = new TargetReader((IVerifiableSession)_session!, _runner, _options.BufferSize);
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            try
            {
                long until = 0;
                for (var i = from; i < to; i++)
                {
                    if (i == from || blocks[i].Range.Start != EndOf(blocks[i - 1]))
                    {
                        // Those that follow each other are one read
                        var last = i;
                        while (last + 1 < to && blocks[last + 1].Range.Start == EndOf(blocks[last]))
                        {
                            last++;
                        }
                        until = EndOf(blocks[last]);
                    }
                    var whole = await reader.ReadAsync(blocks[i].Range.Start, blocks[i].Range.Length!.Value, until, bytes =>
                    {
                        hash.AppendData(bytes.Span);
                        _state.AddReadBack(bytes.Length);
                    }, stop.Token).ConfigureAwait(false);
                    if (!BlockHashes.HashOf(hash).AsSpan().SequenceEqual(blocks[i].Hash.Span) || !whole)
                    {
                        differing.Add(blocks[i]);
                    }
                }
            }
            catch (Exception ex)
            {
                Interlocked.CompareExchange(ref failure, ex, null);
                PartRunner.CancelQuietly(stop);
                throw;
            }
            return differing;
        }

        try
        {
            var found = await Task.WhenAll(Enumerable.Range(0, readers).Select(reader =>
                CompareAsync((int)((long)blocks.Count * reader / readers), (int)((long)blocks.Count * (reader + 1) / readers)))).ConfigureAwait(false);
            return found.SelectMany(differing => differing).ToList();
        }
        catch (Exception) when (failure != null)
        {
            token.ThrowIfCancellationRequested();
            // Not that another reader was stopped because of it
            ExceptionDispatchInfo.Capture(failure).Throw();
            throw;
        }
    }

    private static long EndOf(CheckpointHash block) => block.Range.Start + block.Range.Length!.Value;

    /// <summary>
    /// Checks the content against the expected checksum before the target makes it visible, and discards it on a
    /// mismatch. A checksum only the source reported is skipped when checking it would mean reading the target back.
    /// </summary>
    /// <param name="passed">The content's hash, if it was hashed as it passed</param>
    /// <param name="length">The length of the content</param>
    /// <param name="token">Stops reading the target</param>
    private async Task VerifyChecksumAsync(byte[]? passed, long length, CancellationToken token)
    {
        var expected = _state.ExpectedChecksum();
        if (expected == null)
        {
            return;
        }

        var actual = passed;
        if (actual == null)
        {
            if (_options.ExpectedChecksum == null || _session is not IVerifiableSession verifiable)
            {
                return;
            }
            _state.ReadBack = 0;
            _state.State = TransferState.Verifying;
            using var hash = IncrementalHash.CreateHash(expected.Algorithm);
            using var reader = new TargetReader(verifiable, _runner, _options.BufferSize);
            var whole = await reader.ReadAsync(0, length, length, bytes =>
            {
                hash.AppendData(bytes.Span);
                _state.AddReadBack(bytes.Length);
            }, token).ConfigureAwait(false);
            if (!whole)
            {
                await DiscardSessionAsync().ConfigureAwait(false);
                throw new TransferException($"The target has less than the {length} bytes transferred", TransferErrorKind.Integrity, side: TransferSide.Target);
            }
            actual = hash.GetHashAndReset();
        }

        if (!expected.Matches(actual))
        {
            // The bytes are wrong, so keeping them for a resume would only resume corrupt data
            await DiscardSessionAsync().ConfigureAwait(false);
            throw new TransferException($"The content's {expected.Algorithm.Name} is {Convert.ToHexString(actual).ToLowerInvariant()}, not {expected.ToHex()}", TransferErrorKind.Integrity, side: TransferSide.Engine);
        }
        _state.Verified = expected;
    }

    /// <summary>
    /// The session, opened for the content described so far if it isn't open yet.
    /// </summary>
    private async Task<ITargetSession> EnsureSessionAsync(CancellationToken token)
    {
        if (_session == null)
        {
            // With one connection the first read is what describes the content, and with it the source's limit
            UpdateGate();
            await OpenSessionAsync(new TargetOpenRequest(_state.Info!, bufferSize: _options.BufferSize), token).ConfigureAwait(false);
        }
        return _session!;
    }

    /// <summary>
    /// Opens the target, with the response timeout and the retry policy, the same way for every kind of run.
    /// </summary>
    private async Task OpenSessionAsync(TargetOpenRequest request, CancellationToken token)
    {
        var session = await _runner.RetryAsync(TransferSide.Target, t => _runner.WithResponseTimeoutAsync(TransferSide.Target, t2 => _target.OpenAsync(request, t2), t), token).ConfigureAwait(false);
        if (_capabilities.Verifiable && session is not IVerifiableSession)
        {
            // Without this check a required checksum would silently go unverified
            await DisposeQuietlyAsync(session).ConfigureAwait(false);
            var error = new TransferException($"The target {_target.GetType().Name} says it's Verifiable, but its session doesn't implement IVerifiableSession",
                TransferErrorKind.Unsupported, side: TransferSide.Target);
            throw new TransferFailedException(error, TransferSide.Target);
        }
        _state.Acknowledging = session as IAcknowledgingSession;
        if (_state.Acknowledging != null)
        {
            // It can't take again what it acknowledged, which a transfer that's interrupted has to transfer again up to where
            // its hashes end
            _state.Blocks = null;
        }
        _state.Durable = session as IDurableSession;
        _session = session;
        _state.ResumeToken = _session.ResumeToken;
        _state.Discarded = false;
    }

    /// <summary>
    /// Aborts and forgets the session, so what it wrote is gone and no checkpoint refers to it.
    /// </summary>
    private async Task DiscardSessionAsync()
    {
        var session = _session;
        _session = null;
        _state.Discarded = true;
        if (session != null)
        {
            await AbortQuietlyAsync(session).ConfigureAwait(false);
            await DisposeQuietlyAsync(session).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Releases the session. What an unfinished transfer wrote stays only when there's a checkpoint to continue it from:
    /// without one, nothing would ever find it again.
    /// </summary>
    private async Task CloseSessionAsync()
    {
        var session = _session;
        if (session == null)
        {
            return;
        }
        _session = null;

        try
        {
            if (!_state.Completed && (_options.DiscardPartialOnFailure || GetCheckpoint() == null))
            {
                _state.Discarded = true;
                await AbortQuietlyAsync(session).ConfigureAwait(false);
            }
        }
        finally
        {
            await DisposeQuietlyAsync(session).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Aborts a session, waiting at most <see cref="TransferOptions.ResponseTimeout"/>, so cleaning up after a failure
    /// can't hang the transfer.
    /// </summary>
    private async Task AbortQuietlyAsync(ITargetSession session)
    {
        try
        {
            await _runner.WithResponseTimeoutAsync(TransferSide.Target, session.AbortAsync, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // The transfer already ended with the error that matters; failing to clean up must not replace it
        }
    }

    /// <summary>
    /// Disposes a session, waiting at most <see cref="TransferOptions.ResponseTimeout"/>. A failure to release it can't
    /// change how the transfer ended, so it's ignored.
    /// </summary>
    private async Task DisposeQuietlyAsync(ITargetSession session)
    {
        try
        {
            await _runner.WithResponseTimeoutAsync(TransferSide.Target, _ => session.DisposeAsync().AsTask(), CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // The content is already committed, kept for a resume, or discarded
        }
    }

    private void ThrowIfCallerFailed()
    {
        var failure = Volatile.Read(ref _callerFailure);
        if (failure != null)
        {
            ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }
}
