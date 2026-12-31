using Naqel.Plugins;

namespace Naqel.Plugin.YtDlp;

/// <summary>
/// The room a transfer's videos have in the work folder: what the one yt-dlp is at needs at most, from before it's downloaded until
/// it's whole, and what the whole ones are, until each is saved. So a playlist larger than the folder goes through it, as the
/// next video is downloaded only once there's room for it.
/// </summary>
/// <param name="files">The transfer's files, of whose folder it is</param>
internal sealed class VideoRoom(ITransferFiles files) : IDisposable
{
    private readonly Lock _lock = new();
    // Of each file that's whole and not yet saved, by its path in the folder
    private readonly Dictionary<string, IDisposable> _whole = new(StringComparer.Ordinal);
    private IDisposable? _next;
    private TaskCompletionSource _freed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>
    /// Takes room for the next video, waiting for the transfer's own to be saved where there isn't enough before that.
    /// </summary>
    /// <param name="length">How much it needs at most, or <c>null</c> where nothing says it: then it waits until all of the
    /// transfer's others are saved, and is the only one there</param>
    /// <param name="cancellationToken">Stops waiting</param>
    /// <exception cref="TransferException">There isn't enough, and none of it is the transfer's own: let the transfer fail with it, so it
    /// waits; or there's never enough (<see cref="TransferErrorKind.InsufficientStorage"/>, not transient)</exception>
    public async Task TakeAsync(long? length, CancellationToken cancellationToken)
    {
        GiveBack();
        var taken = await ReserveAsync(length, cancellationToken).ConfigureAwait(false);
        lock (_lock)
        {
            _next = taken;
        }
    }

    /// <summary>Has a video that's whole now keep only what it is.</summary>
    /// <param name="file">The video</param>
    /// <param name="cancellationToken">Stops it, where the transfer's others aren't saved anymore</param>
    public async Task KeepAsync(MadeFile file, CancellationToken cancellationToken)
    {
        // What it needed goes back first: what's written counts already, so there's room for that, or will be at once, where
        // another of the transfer's was just deleted and its room not yet given back
        GiveBack();
        foreach (var part in file.Parts)
        {
            var kept = await ReserveAsync(part.Length, cancellationToken).ConfigureAwait(false);
            lock (_lock)
            {
                if (_whole.Remove(part.Path, out var before))
                {
                    before.Dispose();
                }
                _whole[part.Path] = kept;
            }
        }
    }

    private async Task<IDisposable> ReserveAsync(long? length, CancellationToken cancellationToken)
    {
        while (true)
        {
            Task freed;
            bool own;
            lock (_lock)
            {
                (freed, own) = (_freed.Task, _whole.Count > 0);
            }
            if (length != null || !own)
            {
                try
                {
                    return await files.ReserveAsync(length ?? 0, cancellationToken).ConfigureAwait(false);
                }
                catch (TransferException ex) when (ex is { Kind: TransferErrorKind.InsufficientStorage, IsTransient: true } && own)
                {
                    // There will be more once those are saved
                }
            }
            await freed.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Gives back the room of files that are saved, and aren't in the folder anymore.</summary>
    public void Free(IEnumerable<MadePart> parts)
    {
        TaskCompletionSource freed;
        lock (_lock)
        {
            foreach (var part in parts)
            {
                if (_whole.Remove(part.Path, out var kept))
                {
                    kept.Dispose();
                }
            }
            (freed, _freed) = (_freed, new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
        }
        freed.SetResult();
    }

    /// <summary>Gives back the room of the video yt-dlp was at, which is whole, couldn't be had, or is left as it is.</summary>
    public void GiveBack()
    {
        lock (_lock)
        {
            _next?.Dispose();
            _next = null;
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _next?.Dispose();
            _next = null;
            foreach (var kept in _whole.Values)
            {
                kept.Dispose();
            }
            _whole.Clear();
        }
    }
}
