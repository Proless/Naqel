using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Naqel.Plugins;

namespace Naqel.Plugin.RealDebrid;

/// <summary>
/// A file host's file, downloaded from Real-Debrid. It's asked for the file only once something is read of it, as that
/// counts against the account, and then downloads over HTTP from the link it hands out, asking for a new one when that
/// expires.
/// </summary>
/// <remarks>
/// Real-Debrid hands out another link each time, maybe to another of its servers, so what the content is and its version
/// are the file host's: its link, which leads to one file for good, and the file's length. A transfer can therefore
/// continue after a restart, though its link is a new one. <c>handedOut</c> is told of each file it hands out, which is in
/// the list of the account's downloads since.
/// </remarks>
[SuppressMessage("Design", "CA1001", Justification = "The lock never creates a wait handle, so it holds nothing to release, and a source is a description that isn't disposed")]
internal sealed class HosterSource(Uri link, CheckedFile? known, RealDebridApi api, IDownloads downloads, Func<bool> remote, Action<ReadyFile>? handedOut = null) : ILinkedSource
{
    private readonly SemaphoreSlim _asking = new(1, 1);
    private volatile Fetched? _fetched;

    /// <summary>The file host's link, or Real-Debrid's own for a torrent's file, and once it's asked for, what it's downloaded from.</summary>
    public IReadOnlyList<SourceLink> Links => [new SourceLink(link, IsDirect: false), .. _fetched?.Source.Links ?? []];

    public async Task<SourceInfo> GetInfoAsync(CancellationToken cancellationToken)
    {
        var fetched = await FetchAsync(cancellationToken).ConfigureAwait(false);
        return Describe(fetched.File, await fetched.Source.GetInfoAsync(cancellationToken).ConfigureAwait(false));
    }

    public async Task<SourceRead> OpenReadAsync(ReadRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var fetched = await FetchAsync(cancellationToken).ConfigureAwait(false);
        // Real-Debrid's server knows only its own versions, so what it answers is checked here
        var read = await fetched.Source.OpenReadAsync(new ReadRequest(request.Range), cancellationToken).ConfigureAwait(false);
        var info = Describe(fetched.File, read.Info);
        if (request.IfVersion != null && info.Version != request.IfVersion)
        {
            read.Dispose();
            throw new TransferException($"The file at {link.Host} changed", TransferErrorKind.SourceChanged, side: TransferSide.Source);
        }
        return new SourceRead(read.Content, info);
    }

    private SourceInfo Describe(ReadyFile file, SourceInfo info) => info with
    {
        Identity = $"{RealDebridApi.Service}:{link.AbsoluteUri}",
        Version = info.Length?.ToString(CultureInfo.InvariantCulture),
        Name = known?.Name ?? file.Name ?? info.Name,
        MaxConnections = file.MaxConnections
    };

    // Once for all the parts that read at the same time; a failure is asked again by the next
    private async Task<Fetched> FetchAsync(CancellationToken cancellationToken)
    {
        if (_fetched is { } before)
        {
            return before;
        }
        await _asking.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_fetched is { } fetched)
            {
                return fetched;
            }
            var file = await AskAsync(cancellationToken).ConfigureAwait(false);
            return _fetched = new Fetched(file, downloads.SourceOf(file.Download, new DownloadOptions
            {
                Refresh = async token => (await AskAsync(token).ConfigureAwait(false)).Download
            }));
        }
        finally
        {
            _asking.Release();
        }
    }

    private async Task<ReadyFile> AskAsync(CancellationToken cancellationToken)
    {
        var file = await api.UnrestrictAsync(link, remote(), cancellationToken).ConfigureAwait(false);
        handedOut?.Invoke(file);
        return file;
    }

    private sealed record Fetched(ReadyFile File, ILinkedSource Source);
}
