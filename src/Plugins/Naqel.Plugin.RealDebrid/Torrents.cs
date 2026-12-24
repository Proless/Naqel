using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using Naqel.Plugins;

namespace Naqel.Plugin.RealDebrid;

/// <summary>
/// Torrents that Real-Debrid downloads, for magnet links and torrent files: each job's is in the account from its first run
/// until the job completes or is removed, by an id kept in a file, so a job that goes on later finds it again. One that's only
/// looked at is taken out of the account again at once. One the user has there already is never taken out.
/// </summary>
internal sealed class Torrents : IJobObserver
{
    /// <summary>The most bytes a torrent file may have; those of torrents of terabytes have a few million.</summary>
    public const int MostBytes = 20_000_000;

    // How often it's looked whether Real-Debrid got any further, and how long at most: for a link just typed, whose files are to
    // be shown, and for a job, which then waits in the queue without a place there
    private static readonly TimeSpan Often = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan LookPatience = TimeSpan.FromSeconds(45);
    private static readonly TimeSpan JobPatience = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan Later = TimeSpan.FromMinutes(1);

    private readonly RealDebridApi _api;
    private readonly string _path;
    private readonly Texts _texts;
    private readonly TimeProvider _time;
    private readonly ConcurrentDictionary<string, JobTorrent> _ofJobs;
    private readonly Lock _writing = new();

    public Torrents(RealDebridApi api, string path, Texts texts, TimeProvider time)
    {
        _api = api;
        _path = path;
        _texts = texts;
        _time = time;
        _ofJobs = Load();
    }

    /// <summary>Whether a link is a magnet link or leads to a torrent file, by its address alone.</summary>
    public static bool IsTorrent(Uri link) => link.IsAbsoluteUri &&
        (IsMagnet(link) || link.Scheme is "http" or "https" or "file" or "location" && link.AbsolutePath.EndsWith(".torrent", StringComparison.OrdinalIgnoreCase));

    /// <summary>What a torrent holds, for a link that's only looked at.</summary>
    public async Task<TorrentInfo> LookAsync(Uri link, ILinkReader? reader, CancellationToken cancellationToken)
    {
        var added = await AddAsync(link, reader, cancellationToken).ConfigureAwait(false);
        var isOurs = true;
        try
        {
            var info = await UntilAsync(added, now => now.State != "magnet_conversion", LookPatience, cancellationToken).ConfigureAwait(false);
            isOurs = !IsUnderWay(info);
            ThrowIfFailed(info);
            return info.Files.Count > 0 ? info : throw NotYet(info);
        }
        finally
        {
            try
            {
                if (isOurs)
                {
                    await _api.DeleteAsync(added, CancellationToken.None).ConfigureAwait(false);
                }
            }
            catch (Exception ex) when (ex is TransferException or InvalidOperationException)
            {
                Trace.TraceWarning($"A torrent that was only looked at stays in Real-Debrid's list: {ex.Message}");
            }
        }
    }

    /// <summary>
    /// A job's torrent with the files chosen of it, which Real-Debrid is told to download the first time. It's waited for a
    /// moment, as it often has them already; <see cref="TorrentInfo.State"/> says whether it does.
    /// </summary>
    /// <param name="jobId">The job</param>
    /// <param name="link">Its link</param>
    /// <param name="reader">Reads a torrent file</param>
    /// <param name="choose">The files to download of those there are, or <c>null</c> for all</param>
    /// <param name="cancellationToken">Stops waiting</param>
    /// <exception cref="TransferException">What's in it isn't known yet, or it can't be downloaded</exception>
    public async Task<TorrentInfo> OfJobAsync(string jobId, Uri link, ILinkReader? reader, Func<TorrentInfo, IReadOnlyCollection<long>?> choose, CancellationToken cancellationToken)
    {
        var torrent = _ofJobs.GetValueOrDefault(jobId)?.Torrent;
        if (torrent == null || await FindAsync(jobId, torrent, cancellationToken).ConfigureAwait(false) is null)
        {
            torrent = await AddAsync(link, reader, cancellationToken).ConfigureAwait(false);
            Keep(jobId, new JobTorrent(torrent, IsOurs: true));
            if (IsUnderWay(await _api.TorrentAsync(torrent, cancellationToken).ConfigureAwait(false)))
            {
                Keep(jobId, new JobTorrent(torrent, IsOurs: false));
            }
        }
        var info = await UntilAsync(torrent, now => now.State != "magnet_conversion", JobPatience, cancellationToken).ConfigureAwait(false);
        if (info.State == "waiting_files_selection")
        {
            await _api.SelectAsync(torrent, choose(info), cancellationToken).ConfigureAwait(false);
            info = await UntilAsync(torrent, now => now.State != "waiting_files_selection" && !IsAtWork(now), JobPatience, cancellationToken).ConfigureAwait(false);
        }
        if (IsFailed(info))
        {
            // Tried again, it's added anew
            await ForgetAsync(jobId, cancellationToken).ConfigureAwait(false);
            ThrowIfFailed(info);
        }
        return info.Files.Count > 0 ? info : throw NotYet(info);
    }

    /// <summary>Takes a job's torrent out of the account, if it has one there.</summary>
    public async Task ForgetAsync(string jobId, CancellationToken cancellationToken)
    {
        if (_ofJobs.TryGetValue(jobId, out var known))
        {
            if (known.IsOurs)
            {
                await _api.DeleteAsync(known.Torrent, cancellationToken).ConfigureAwait(false);
            }
            _ofJobs.TryRemove(jobId, out _);
            Save();
        }
    }

    /// <inheritdoc />
    public Task OnEventAsync(JobEvent jobEvent, CancellationToken cancellationToken) =>
        // Also once the user has another resolver take it
        jobEvent.Kind is JobEventKind.Completed or JobEventKind.Removed || jobEvent.Job.Resolver != RealDebridApi.Service ? ForgetAsync(jobEvent.Job.Id, cancellationToken) : Task.CompletedTask;

    /// <summary>Whether Real-Debrid has all it was told to download.</summary>
    public static bool IsReady(TorrentInfo info) => info.State == "downloaded";

    /// <summary>Has a job wait in the queue for Real-Debrid, saying how far it is.</summary>
    public TransferException NotYet(TorrentInfo info) => new(info.State switch
    {
        "downloading" => _texts.Of("torrentDownloading", ("progress", info.Progress)),
        "compressing" or "uploading" => _texts.Of("torrentPreparing"),
        "queued" => _texts.Of("torrentQueued"),
        _ => _texts.Of("torrentReading")
    }, TransferErrorKind.RateLimited, isTransient: true, TransferSide.Source, Later);

    private void ThrowIfFailed(TorrentInfo info)
    {
        if (IsFailed(info))
        {
            var (key, kind) = info.State switch
            {
                "dead" => ("torrentDead", TransferErrorKind.NotFound),
                "virus" => ("torrentVirus", TransferErrorKind.AccessDenied),
                "magnet_error" => ("magnetFailed", TransferErrorKind.NotFound),
                _ => ("torrentFailed", TransferErrorKind.Protocol)
            };
            throw new TransferException(_texts.Of(key), kind, side: TransferSide.Source);
        }
    }

    private static bool IsFailed(TorrentInfo info) => info.State is "error" or "magnet_error" or "virus" or "dead";

    // Before anyone selected its files a torrent just added can't be, so it's one the user added
    private static bool IsUnderWay(TorrentInfo info) => IsAtWork(info) || IsReady(info);

    private static bool IsAtWork(TorrentInfo info) => info.State is "queued" or "downloading" or "compressing" or "uploading";

    private static bool IsMagnet(Uri link) => link.Scheme == "magnet";

    // Not stopped once it's asked for, as one that's added has to be known to be taken out again
    private async Task<TorrentId> AddAsync(Uri link, ILinkReader? reader, CancellationToken cancellationToken)
    {
        if (IsMagnet(link))
        {
            cancellationToken.ThrowIfCancellationRequested();
            return await _api.AddMagnetAsync(link, CancellationToken.None).ConfigureAwait(false);
        }
        var file = reader == null
            ? throw new TransferException(_texts.Of("notATorrent"), TransferErrorKind.Unsupported, side: TransferSide.Source)
            : await reader.ReadAsync(link, MostBytes, cancellationToken).ConfigureAwait(false);
        // A dictionary, as every torrent file is; not a page that says something else
        return file is [(byte)'d', ..]
            ? await _api.AddTorrentAsync(file, CancellationToken.None).ConfigureAwait(false)
            : throw new TransferException(_texts.Of("notATorrent"), TransferErrorKind.Unsupported, side: TransferSide.Source);
    }

    // A job's torrent as it is, or null where the user removed it at Real-Debrid
    private async Task<TorrentInfo?> FindAsync(string jobId, TorrentId torrent, CancellationToken cancellationToken)
    {
        try
        {
            return await _api.TorrentAsync(torrent, cancellationToken).ConfigureAwait(false);
        }
        catch (RealDebridException ex) when (ex.Code == RealDebridException.NoSuchThing)
        {
            _ofJobs.TryRemove(jobId, out _);
            return null;
        }
    }

    // The torrent once it's as it's waited for, or as it is when that takes too long
    private async Task<TorrentInfo> UntilAsync(TorrentId torrent, Func<TorrentInfo, bool> reached, TimeSpan patience, CancellationToken cancellationToken)
    {
        var started = _time.GetTimestamp();
        while (true)
        {
            var info = await _api.TorrentAsync(torrent, cancellationToken).ConfigureAwait(false);
            if (reached(info) || _time.GetElapsedTime(started) >= patience)
            {
                return info;
            }
            await Task.Delay(Often, _time, cancellationToken).ConfigureAwait(false);
        }
    }

    private void Keep(string jobId, JobTorrent torrent)
    {
        _ofJobs[jobId] = torrent;
        Save();
    }

    private ConcurrentDictionary<string, JobTorrent> Load()
    {
        try
        {
            if (File.Exists(_path) && JsonSerializer.Deserialize<Dictionary<string, JobTorrent>>(File.ReadAllText(_path)) is { } kept)
            {
                return new(kept, StringComparer.Ordinal);
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning($"Which torrents are Naqel's at Real-Debrid can't be read, so they're added anew: {ex.Message}");
        }
        return new(StringComparer.Ordinal);
    }

    // Replaced as a whole, so it's never half written
    private void Save()
    {
        lock (_writing)
        {
            File.WriteAllText(_path + ".new", JsonSerializer.Serialize(new Dictionary<string, JobTorrent>(_ofJobs)));
            File.Move(_path + ".new", _path, overwrite: true);
        }
    }

    // A job's torrent, and whether it's there for the job, so it goes with it
    private sealed record JobTorrent(TorrentId Torrent, bool IsOurs);
}
