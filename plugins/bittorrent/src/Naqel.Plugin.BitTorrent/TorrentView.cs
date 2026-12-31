using System.Globalization;
using MonoTorrent;
using MonoTorrent.Client;
using MonoTorrent.Trackers;
using Naqel.Plugins;

namespace Naqel.Plugin.BitTorrent;

/// <summary>
/// A torrent's transfer as a view while it runs, in groups a UI may show on tabs of their own: the peers it's connected to,
/// the fastest first, its trackers with what they said, and the torrent itself.
/// </summary>
internal static class TorrentView
{
    /// <summary>The most peers shown, of the fastest; a swarm can have hundreds.</summary>
    public const int MostPeers = 100;

    /// <summary>A tracker's state, as its column says it, translated as <c>tables.trackers.columns.status.values.&lt;state&gt;</c>.</summary>
    public static readonly IReadOnlyDictionary<TrackerState, string> States = new Dictionary<TrackerState, string>
    {
        [TrackerState.Unknown] = "Waiting",
        [TrackerState.Connecting] = "Connecting",
        [TrackerState.Ok] = "Working",
        [TrackerState.Offline] = "Offline",
        [TrackerState.InvalidResponse] = "Failing"
    };

    /// <summary>A transfer's torrent, with MonoTorrent's manager while it has it, and the peers of that.</summary>
    public static PluginView Of(TorrentTransfer transfer, TorrentManager? manager, IReadOnlyList<PeerId> peers) => new()
    {
        Blocks =
        [
            .. transfer.StorageUnavailable
                ? [new NoticeBlock(NoticeTone.Warning, "Storage unavailable") { Text = "Seeding resumes when the storage is available again.", Key = "notices.storageUnavailable" }]
                : Array.Empty<ViewBlock>(),
            new GroupBlock("peers", "Peers", [PeersOf(peers)]),
            new GroupBlock("trackers", "Trackers", [new TableBlock(
                "trackers",
                "Trackers",
                [
                    new TableColumn("address", "Address", FactKind.Text),
                    new TableColumn("status", "Status", FactKind.Text),
                    new TableColumn("seeds", "Seeds", FactKind.Count),
                    new TableColumn("peers", "Peers", FactKind.Count),
                    new TableColumn("message", "Message", FactKind.Text)
                ],
                [.. (manager == null ? TrackersOf(transfer) : TrackersOf(manager)).DistinctBy(row => row.Id)])
            {
                Empty = "No trackers. Peers are found through DHT and peer exchange."
            }]),
            new GroupBlock("torrent", "Torrent", [new FactsBlock(FactsOf(transfer, manager))])
        ]
    };

    private static TableBlock PeersOf(IReadOnlyList<PeerId> peers) => new(
        "peers",
        "Peers",
        [
            new TableColumn("address", "Address", FactKind.Text),
            new TableColumn("client", "Client", FactKind.Text),
            new TableColumn("progress", "Progress", FactKind.Percent),
            new TableColumn("downloading", "Downloading", FactKind.Rate),
            new TableColumn("uploading", "Uploading", FactKind.Rate)
        ],
        [
            .. peers
                .Where(peer => peer.IsConnected)
                .DistinctBy(peer => AddressOf(peer.Uri))
                .OrderByDescending(peer => peer.Monitor.DownloadRate + peer.Monitor.UploadRate)
                .ThenBy(peer => peer.Uri.ToString(), StringComparer.Ordinal)
                .Take(MostPeers)
                .Select(peer => new TableRow(AddressOf(peer.Uri),
                [
                    TableCell.TextOf(AddressOf(peer.Uri)),
                    TableCell.TextOf(peer.ClientApp.ToString()),
                    TableCell.NumberOf(peer.BitField.PercentComplete / 100),
                    TableCell.NumberOf(peer.Monitor.DownloadRate),
                    TableCell.NumberOf(peer.Monitor.UploadRate)
                ]))
        ])
    {
        Empty = "No connected peers."
    };

    private static IEnumerable<TableRow> TrackersOf(TorrentManager manager) =>
        manager.TrackerManager.Tiers.SelectMany(tier => tier.Trackers.Select(tracker =>
        {
            // What the tier's tracker last said of the swarm, for the one it uses
            ScrapeInfo? scrape = tier.ActiveTracker == tracker && tier.ScrapeInfo.Count > 0 ? tier.ScrapeInfo.Values.First() : null;
            return new TableRow(tracker.Uri.ToString(),
            [
                TableCell.TextOf(tracker.Uri.ToString()),
                TableCell.TextOf(States.GetValueOrDefault(tracker.Status, States[TrackerState.Unknown])),
                CountOf(scrape?.Complete),
                CountOf(scrape?.Incomplete),
                TableCell.TextOf(Said(tracker.FailureMessage) ?? Said(tracker.WarningMessage))
            ]);
        }));

    // While it's stopped, those it asks once it runs
    private static IEnumerable<TableRow> TrackersOf(TorrentTransfer transfer) =>
        (transfer.Torrent?.AnnounceUrls.SelectMany(tier => tier) ?? transfer.Magnet?.AnnounceUrls ?? [])
            .Select(address => Uri.TryCreate(address, UriKind.Absolute, out var tracker) ? tracker.ToString() : address)
            .Select(address => new TableRow(address, [TableCell.TextOf(address), TableCell.TextOf(States[TrackerState.Unknown]), new TableCell(), new TableCell(), new TableCell()]));

    // A tracker's count, which it leaves out as less than none
    private static TableCell CountOf(int? count) => count >= 0 ? TableCell.NumberOf(count.Value) : new TableCell();

    // The torrent's own, once its metadata is there
    private static List<Fact> FactsOf(TorrentTransfer transfer, TorrentManager? manager)
    {
        List<Fact> facts = [Fact.TextOf("infoHash", "Info hash", transfer.Id)];
        if (transfer is { Torrent: { } torrent, Progress: { } progress })
        {
            facts.Add(Fact.NumberOf("pieces", "Pieces", FactKind.Count, torrent.PieceCount));
            facts.Add(Fact.NumberOf("pieceSize", "Piece size", FactKind.Bytes, torrent.PieceLength));
            facts.Add(Fact.NumberOf("has", "Downloaded", FactKind.Percent, DownloadedOf(transfer, torrent, progress, manager)));
            if (Said(torrent.CreatedBy) is { } createdBy)
            {
                facts.Add(Fact.TextOf("createdBy", "Created by", createdBy));
            }
            if (Said(torrent.Comment) is { } comment)
            {
                facts.Add(Fact.TextOf("comment", "Comment", comment));
            }
        }
        return facts;
    }

    // The share of its pieces that came, though those that are only saved and can't be shared MonoTorrent doesn't have
    private static double DownloadedOf(TorrentTransfer transfer, Torrent torrent, TorrentProgress progress, TorrentManager? manager) =>
        progress.Complete ? (double)transfer.Layout!.Needed.Count(needed => needed) / torrent.PieceCount
            : transfer.InOrder?.Downloaded ?? (manager?.Bitfield ?? progress.All!).PercentComplete / 100;

    // A peer's address, as an IP address and a port
    private static string AddressOf(Uri peer) => string.Create(CultureInfo.InvariantCulture, $"{peer.Host}:{peer.Port}");

    private static string? Said(string? text) => string.IsNullOrWhiteSpace(text) ? null : text;
}
