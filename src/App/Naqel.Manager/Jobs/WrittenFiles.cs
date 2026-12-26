using Naqel.Storage;

namespace Naqel.Manager;

/// <summary>
/// The files jobs of Naqel's own engine write now, so that what comes of two for the same file is what they were asked for:
/// one that keeps both files takes the next name, one that replaces the file waits in the queue for the other to finish, and
/// one that's to fail when there's one does so at once, rather than at its end. That every file is whole is up to the
/// storages, whatever this knows.
/// </summary>
/// <param name="freed">Called when a file a job waits for is free</param>
internal sealed class WrittenFiles(Action freed)
{
    private readonly Lock _lock = new();
    // How many jobs write each file; more than one only while all of them keep both, each under a free name in the end
    private readonly Dictionary<string, (int Jobs, bool Alone)> _written = new(StringComparer.Ordinal);
    // What each job that came later waits for, until it has it
    private readonly Dictionary<string, FileWait> _waiting = new(StringComparer.Ordinal);

    /// <summary>
    /// Has a job write the file <paramref name="target"/> writes, or one beside it when it's to keep both.
    /// </summary>
    /// <param name="jobId">The job</param>
    /// <param name="destination">Where it saves to</param>
    /// <param name="target">What that resolved to for the file</param>
    /// <param name="about">What's known of the content</param>
    /// <param name="cancellationToken">Stops looking for a free name</param>
    /// <returns>The target to write with, and what to dispose of once it's written; <c>null</c> for one that's no file</returns>
    /// <exception cref="FileInUseException">Another job writes the file it's to replace, and it's to wait for that</exception>
    /// <exception cref="TransferException">Another job writes the file, and it's to fail when there's one</exception>
    public async Task<(ITransferTarget Target, IDisposable? Claim)> ClaimAsync(string jobId, Uri destination, ITransferTarget target, SourceInfo about, CancellationToken cancellationToken)
    {
        if (TargetFile.Of(target, destination, about) is not { } file)
        {
            return (target, null);
        }
        var key = file.KeyOf(file.Path);
        if (file.Mode != WriteMode.KeepBoth)
        {
            var waits = file.Mode == WriteMode.Overwrite;
            return TryTake(jobId, key, alone: true, waits ? file.Name : null) is { } claim ? (target, claim)
                : throw (waits ? new FileInUseException(file.Name)
                    : new TransferException($"Another transfer is saving '{file.Name}' already", TransferErrorKind.AlreadyExists, side: TransferSide.Target));
        }
        if (TryTake(jobId, key, alone: false) is { } shared)
        {
            return (target, shared);
        }
        for (var number = 1; ; number++)
        {
            var beside = file.Numbered(number);
            if (TryTake(jobId, file.KeyOf(beside), alone: true) is not { } claim)
            {
                continue;
            }
            var free = false;
            try
            {
                free = !await file.ExistsAsync(beside, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                if (!free)
                {
                    claim.Dispose();
                }
            }
            if (free)
            {
                return (file.TargetAt(beside), claim);
            }
        }
    }

    /// <summary>What <paramref name="jobId"/> waits for, also once that's free, until it has it; <c>null</c> for nothing.</summary>
    public FileWait? WaitOf(string jobId)
    {
        lock (_lock)
        {
            return _waiting.GetValueOrDefault(jobId);
        }
    }

    /// <summary>Whether a job writes the file with <paramref name="key"/>.</summary>
    public bool IsWritten(string key)
    {
        lock (_lock)
        {
            return _written.ContainsKey(key);
        }
    }

    /// <summary>Forgets what a job that's removed waited for.</summary>
    public void Forget(string jobId)
    {
        lock (_lock)
        {
            _waiting.Remove(jobId);
        }
    }

    // With a name to wait for, a job that doesn't get the file waits for it, noted before the other can have finished
    private Claim? TryTake(string jobId, string key, bool alone, string? waitsFor = null)
    {
        lock (_lock)
        {
            var (jobs, others) = _written.GetValueOrDefault(key);
            if (jobs > 0 && (alone || others))
            {
                if (waitsFor != null)
                {
                    _waiting[jobId] = new FileWait(key, waitsFor);
                }
                return null;
            }
            _written[key] = (jobs + 1, alone);
            _waiting.Remove(jobId);
            return new Claim(this, key);
        }
    }

    private void Release(string key)
    {
        bool waitedFor;
        lock (_lock)
        {
            var (jobs, alone) = _written[key];
            if (jobs > 1)
            {
                _written[key] = (jobs - 1, alone);
                return;
            }
            _written.Remove(key);
            waitedFor = _waiting.Values.Any(wait => wait.Key == key);
        }
        if (waitedFor)
        {
            freed();
        }
    }

    private sealed class Claim(WrittenFiles files, string key) : IDisposable
    {
        private int _released;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _released, 1) == 0)
            {
                files.Release(key);
            }
        }
    }
}

/// <summary>A file a job waits for.</summary>
/// <param name="Key">Which one it is</param>
/// <param name="Name">Its name, for the user</param>
internal sealed record FileWait(string Key, string Name);
