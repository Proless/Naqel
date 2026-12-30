namespace Naqel.Plugin.RealDebrid;

/// <summary>
/// A file of a torrent. What it holds is what the torrent says, whoever adds it and whatever link Real-Debrid has it under,
/// so a transfer goes on also after the torrent was added anew.
/// </summary>
internal sealed class TorrentSource : ILinkedSource
{
    private readonly TorrentInfo _torrent;
    private readonly TorrentFile _file;
    private readonly HosterSource? _downloaded;
    private readonly Func<TransferException>? _notYet;
    private readonly Func<Task>? _gone;

    /// <summary>One Real-Debrid doesn't have yet, saying so when it's read.</summary>
    public TorrentSource(TorrentInfo torrent, TorrentFile file, Func<TransferException> notYet)
    {
        _torrent = torrent;
        _file = file;
        _notYet = notYet;
    }

    /// <summary>One it downloaded.</summary>
    /// <param name="torrent">The torrent</param>
    /// <param name="file">The file of it</param>
    /// <param name="downloaded">The file at Real-Debrid</param>
    /// <param name="gone">Told when Real-Debrid no longer has it, so the torrent is added anew the next time</param>
    public TorrentSource(TorrentInfo torrent, TorrentFile file, HosterSource downloaded, Func<Task> gone)
    {
        _torrent = torrent;
        _file = file;
        _downloaded = downloaded;
        _gone = gone;
    }

    /// <summary>The torrent's magnet link, and those of the file once Real-Debrid has it.</summary>
    public IReadOnlyList<SourceLink> Links => _torrent.Hash.Length > 0
        ? [new SourceLink(Torrents.MagnetOf(_torrent.Hash, _torrent.Name), IsDirect: false), .. _downloaded?.Links ?? []]
        : _downloaded?.Links ?? [];

    public Task<SourceInfo> GetInfoAsync(CancellationToken cancellationToken) =>
        ReadAsync(async source => Describe(await source.GetInfoAsync(cancellationToken).ConfigureAwait(false)));

    public Task<SourceRead> OpenReadAsync(ReadRequest request, CancellationToken cancellationToken) => ReadAsync(async source =>
    {
        var read = await source.OpenReadAsync(request, cancellationToken).ConfigureAwait(false);
        return new SourceRead(read.Content, Describe(read.Info));
    });

    private async Task<T> ReadAsync<T>(Func<HosterSource, Task<T>> read)
    {
        try
        {
            return await read(_downloaded ?? throw _notYet!()).ConfigureAwait(false);
        }
        catch (RealDebridException ex) when (ex.Kind == TransferErrorKind.NotFound && _gone != null)
        {
            await _gone().ConfigureAwait(false);
            throw;
        }
    }

    private SourceInfo Describe(SourceInfo info) => info with
    {
        Identity = $"{RealDebridApi.Service}:btih:{_torrent.Hash.ToUpperInvariant()}:{_file.Path}",
        Name = _file.Path.Split('/')[^1]
    };
}

/// <summary>Stands in for a file's source where only its place matters, as when it's asked whether a file is chosen.</summary>
internal sealed class NoSource : ITransferSource
{
    public static NoSource Instance { get; } = new();

    public Task<SourceInfo> GetInfoAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<SourceRead> OpenReadAsync(ReadRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();
}
