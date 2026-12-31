using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using Naqel.Plugins;

namespace Naqel.Plugin.RealDebrid;

/// <summary>
/// Torrents that Real-Debrid downloads, for magnet links and torrent files: each transfer's is in the account from its first run
/// until the transfer completes or is removed, by an id kept in a file, so a transfer that goes on later finds it again. One that's only
/// looked at is taken out of the account again at once. One the user has there already is never taken out, such as one added
/// on Real-Debrid's site, which has a link of its own (<see cref="LinkOf"/>).
/// </summary>
internal sealed class Torrents : ITransferObserver
{
    /// <summary>The most bytes a torrent file may have; those of torrents of terabytes have a few million.</summary>
    public const int MostBytes = 20_000_000;

    // How often it's looked whether Real-Debrid got any further, and how long at most: for a link just typed, whose files are to
    // be shown, and for a transfer, which then waits in the queue without a place there
    private static readonly TimeSpan Often = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan LookPatience = TimeSpan.FromSeconds(45);
    private static readonly TimeSpan TransferPatience = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan Later = TimeSpan.FromMinutes(1);

    private readonly RealDebridApi _api;
    private readonly string _path;
    private readonly Texts _texts;
    private readonly TimeProvider _time;
    private readonly ConcurrentDictionary<string, TransferTorrent> _ofTransfers;
    private readonly ConcurrentDictionary<string, bool> _lookedAt = new(StringComparer.Ordinal);
    private readonly Lock _writing = new();

    // Of a link to a torrent in the account
    private const string Scheme = "real-debrid";
    private const string Host = "real-debrid.com";

    public Torrents(RealDebridApi api, string path, Texts texts, TimeProvider time)
    {
        _api = api;
        _path = path;
        _texts = texts;
        _time = time;
        _ofTransfers = Load();
    }

    /// <summary>Whether a link is a magnet link or leads to a torrent file or to one in the account, by its address alone.</summary>
    public static bool IsTorrent(Uri link) => link.IsAbsoluteUri &&
        (IsMagnet(link) || IdOf(link) != null || link.Scheme is "http" or "https" or "file" or "location" && link.AbsolutePath.EndsWith(".torrent", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The link to a torrent that's in the account, <c>real-debrid://real-debrid.com/torrents/&lt;id&gt;/&lt;name&gt;</c>, which only this plugin
    /// takes: its files are those selected there. Its name is only for people to read.
    /// </summary>
    public static Uri LinkOf(string id, string name) =>
        new($"{Scheme}://{Host}/torrents/{Uri.EscapeDataString(id)}{(name.Trim('.', ' ').Length > 0 ? "/" + Uri.EscapeDataString(name) : "")}");

    /// <summary>The id of the torrent in the account that a link leads to (<see cref="LinkOf"/>), or <c>null</c> for any other link.</summary>
    public static string? IdOf(Uri link) =>
        link.IsAbsoluteUri && link.Scheme == Scheme && link.Host == Host && link.Segments is [_, "torrents/", var id, ..] && id.Trim('/') is { Length: > 0 } found ? Uri.UnescapeDataString(found) : null;

    /// <summary>A torrent's magnet link, by its hash and its name, whatever it was added by.</summary>
    public static Uri MagnetOf(string hash, string name) => new($"magnet:?xt=urn:btih:{hash}&dn={Uri.EscapeDataString(name)}");

    /// <summary>
    /// Whether a torrent in the account is there for one of <paramref name="transfers"/>, or only to be looked at, rather than for
    /// the user. A removed transfer is forgotten a moment later, but its torrent is the user's at once, unless Naqel added it and
    /// so is about to delete it.
    /// </summary>
    public (bool ForATransfer, bool OnlyLookedAt) UseOf(TorrentId torrent, IReadOnlySet<string> transfers) =>
        (_ofTransfers.Any(transfer => transfer.Value.Torrent == torrent && (transfer.Value.IsOurs || transfers.Contains(transfer.Key))), _lookedAt.ContainsKey(torrent.Id));

    /// <summary>What a torrent holds, for a link that's only looked at.</summary>
    public async Task<TorrentInfo> LookAsync(Uri link, ILinkReader? reader, CancellationToken cancellationToken)
    {
        if (IdOf(link) is { } id)
        {
            var there = await InAccountAsync(() => _api.FindTorrentAsync(id, cancellationToken)).ConfigureAwait(false);
            var found = await UntilAsync(there.Torrent, now => now.State != "magnet_conversion", LookPatience, cancellationToken).ConfigureAwait(false);
            ThrowIfFailed(found);
            return found.Files.Count > 0 ? found : throw NotYet(found);
        }
        var added = await AddAsync(link, reader, cancellationToken).ConfigureAwait(false);
        var isOurs = true;
        _lookedAt[added.Id] = true;
        try
        {
            var info = await UntilAsync(added, now => now.State != "magnet_conversion", LookPatience, cancellationToken).ConfigureAwait(false);
            isOurs = !IsUnderWay(info);
            if (!isOurs)
            {
                _lookedAt.TryRemove(added.Id, out _);
            }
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
                _lookedAt.TryRemove(added.Id, out _);
                Trace.TraceWarning($"A torrent that was only looked at stays in Real-Debrid's list: {ex.Message}");
            }
        }
    }

    /// <summary>
    /// A transfer's torrent with the files chosen of it, which Real-Debrid is told to download the first time. It's waited for a
    /// moment, as it often has them already; <see cref="TorrentInfo.State"/> says whether it does.
    /// </summary>
    /// <param name="transferId">The transfer</param>
    /// <param name="link">Its link</param>
    /// <param name="reader">Reads a torrent file</param>
    /// <param name="choose">The files to download of those there are, or <c>null</c> for all</param>
    /// <param name="cancellationToken">Stops waiting</param>
    /// <exception cref="TransferException">What's in it isn't known yet, or it can't be downloaded</exception>
    public async Task<TorrentInfo> OfTransferAsync(string transferId, Uri link, ILinkReader? reader, Func<TorrentInfo, IReadOnlyCollection<long>?> choose, CancellationToken cancellationToken)
    {
        if (IdOf(link) is { } id)
        {
            return await OfAccountAsync(transferId, id, choose, cancellationToken).ConfigureAwait(false);
        }
        var torrent = _ofTransfers.GetValueOrDefault(transferId)?.Torrent;
        if (torrent == null || await FindAsync(transferId, torrent, cancellationToken).ConfigureAwait(false) is null)
        {
            torrent = await AddAsync(link, reader, cancellationToken).ConfigureAwait(false);
            Keep(transferId, new TransferTorrent(torrent, IsOurs: true));
            if (IsUnderWay(await _api.TorrentAsync(torrent, cancellationToken).ConfigureAwait(false)))
            {
                Keep(transferId, new TransferTorrent(torrent, IsOurs: false));
            }
        }
        var info = await SelectedAsync(torrent, choose, cancellationToken).ConfigureAwait(false);
        if (IsFailed(info))
        {
            // Tried again, it's added anew
            await ForgetAsync(transferId, cancellationToken).ConfigureAwait(false);
            ThrowIfFailed(info);
        }
        return info.Files.Count > 0 ? info : throw NotYet(info);
    }

    // One the user has in the account. Once Real-Debrid has all of it, what it holds is kept with the transfer: its files can be had
    // by their links also after the user took it out of the account, as they may once it's in Naqel
    private async Task<TorrentInfo> OfAccountAsync(string transferId, string id, Func<TorrentInfo, IReadOnlyCollection<long>?> choose, CancellationToken cancellationToken)
    {
        if (_ofTransfers.GetValueOrDefault(transferId)?.Ready is { } ready)
        {
            return ready;
        }
        var (torrent, info) = await InAccountAsync(() => _api.FindTorrentAsync(id, cancellationToken)).ConfigureAwait(false);
        if (!IsReady(info))
        {
            info = await SelectedAsync(torrent, choose, cancellationToken).ConfigureAwait(false);
        }
        ThrowIfFailed(info);
        Keep(transferId, new TransferTorrent(torrent, IsOurs: false, IsReady(info) ? info : null));
        return info.Files.Count > 0 ? info : throw NotYet(info);
    }

    private async Task<T> InAccountAsync<T>(Func<Task<T>> ask)
    {
        try
        {
            return await ask().ConfigureAwait(false);
        }
        catch (RealDebridException ex) when (ex.Code == RealDebridException.NoSuchThing)
        {
            throw new TransferException(_texts.Of("torrentGone"), TransferErrorKind.NotFound, side: TransferSide.Source, innerException: ex);
        }
    }

    // Once its files are known and those chosen are selected, and as far as Real-Debrid gets with them in a moment
    private async Task<TorrentInfo> SelectedAsync(TorrentId torrent, Func<TorrentInfo, IReadOnlyCollection<long>?> choose, CancellationToken cancellationToken)
    {
        var info = await UntilAsync(torrent, now => now.State != "magnet_conversion", TransferPatience, cancellationToken).ConfigureAwait(false);
        if (info.State == "waiting_files_selection")
        {
            await _api.SelectAsync(torrent, choose(info), cancellationToken).ConfigureAwait(false);
            info = await UntilAsync(torrent, now => now.State != "waiting_files_selection" && !IsAtWork(now), TransferPatience, cancellationToken).ConfigureAwait(false);
        }
        return info;
    }

    /// <summary>Takes a transfer's torrent out of the account, if it has one there.</summary>
    public async Task ForgetAsync(string transferId, CancellationToken cancellationToken)
    {
        if (_ofTransfers.TryGetValue(transferId, out var known))
        {
            if (known.IsOurs)
            {
                await _api.DeleteAsync(known.Torrent, cancellationToken).ConfigureAwait(false);
            }
            _ofTransfers.TryRemove(transferId, out _);
            Save();
        }
    }

    /// <inheritdoc />
    public async Task OnEventAsync(TransferEvent transferEvent, CancellationToken cancellationToken)
    {
        var transfer = transferEvent.Transfer;
        // Also once the user has another resolver take it
        if (transferEvent.Kind is TransferEventKind.Completed or TransferEventKind.Removed || transfer.Resolver != RealDebridApi.Service)
        {
            await ForgetAsync(transfer.Id, cancellationToken).ConfigureAwait(false);
        }
        else if (transferEvent.Kind == TransferEventKind.Added && IdOf(transfer.Reference) is { } id)
        {
            // It may wait in the queue for long, and the user take the torrent out of the account meanwhile
            var (torrent, info) = await _api.FindTorrentAsync(id, cancellationToken).ConfigureAwait(false);
            if (IsReady(info) && !_ofTransfers.ContainsKey(transfer.Id))
            {
                Keep(transfer.Id, new TransferTorrent(torrent, IsOurs: false, info));
            }
        }
    }

    /// <summary>Whether Real-Debrid has all it was told to download.</summary>
    public static bool IsReady(TorrentInfo info) => info.State == "downloaded";

    /// <summary>Has a transfer wait in the queue for Real-Debrid, saying how far it is.</summary>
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

    // A transfer's torrent as it is, or null where the user removed it at Real-Debrid
    private async Task<TorrentInfo?> FindAsync(string transferId, TorrentId torrent, CancellationToken cancellationToken)
    {
        try
        {
            return await _api.TorrentAsync(torrent, cancellationToken).ConfigureAwait(false);
        }
        catch (RealDebridException ex) when (ex.Code == RealDebridException.NoSuchThing)
        {
            _ofTransfers.TryRemove(transferId, out _);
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

    private void Keep(string transferId, TransferTorrent torrent)
    {
        _ofTransfers[transferId] = torrent;
        Save();
    }

    private ConcurrentDictionary<string, TransferTorrent> Load()
    {
        try
        {
            if (File.Exists(_path) && JsonSerializer.Deserialize<Dictionary<string, TransferTorrent>>(File.ReadAllText(_path)) is { } kept)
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

    private void Save()
    {
        lock (_writing)
        {
            WholeFile.Replace(_path, JsonSerializer.Serialize(new Dictionary<string, TransferTorrent>(_ofTransfers)));
        }
    }

    // A transfer's torrent, whether it's there for the transfer, so it goes with it, and for the user's own what's in it, once Real-Debrid has it
    private sealed record TransferTorrent(TorrentId Torrent, bool IsOurs, TorrentInfo? Ready = null);
}
