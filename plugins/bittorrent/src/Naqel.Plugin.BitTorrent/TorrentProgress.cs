using System.Text.Json;
using MonoTorrent;

namespace Naqel.Plugin.BitTorrent;

/// <summary>
/// The pieces a torrent has, as they're kept with its transfer: those known to be on the storage's disk, and those that only may
/// be, as they were written since, which are compared with the torrent's hashes before they count after a restart. So
/// a torrent goes on at once, however large it is, and nothing is taken for saved that a crash or a server lost.
/// </summary>
internal sealed class TorrentProgress
{
    /// <summary>The engine state's key for it.</summary>
    public const string Key = "pieces";

    private readonly Dictionary<int, bool> _found = [];

    /// <summary>A torrent of so many pieces, with none of them.</summary>
    public TorrentProgress(int pieces)
    {
        Sure = new BitField(pieces);
        Unsure = new BitField(pieces);
    }

    /// <summary>The pieces that are on the storage's disk.</summary>
    public BitField Sure { get; private set; }

    /// <summary>The pieces that were right as they came, but may not be on the storage's disk.</summary>
    public BitField Unsure { get; private set; }

    /// <summary>Whether all files that are downloaded were saved.</summary>
    public bool Complete { get; set; }

    /// <summary>All pieces that were right as they came.</summary>
    public BitField All => new BitField(Sure).Or(Unsure);

    /// <summary>Whether a piece was right as it came.</summary>
    public bool Has(int piece) => Sure[piece] || Unsure[piece];

    /// <summary>A piece is there, on the disk or perhaps, or isn't.</summary>
    public void Set(int piece, bool there, bool sure = true)
    {
        Sure[piece] = there && sure;
        Unsure[piece] = there && !sure;
    }

    /// <summary>These pieces are there: those that were sure still are, and the others are once they were flushed.</summary>
    public void Take(ReadOnlyBitField pieces, bool flushed)
    {
        Sure = flushed ? new BitField(pieces) : new BitField(Sure).And(pieces);
        Unsure = new BitField(pieces).NAnd(Sure);
    }

    /// <summary>All pieces are to be compared before they count.</summary>
    public void Doubt()
    {
        Unsure = All;
        Sure = new BitField(Sure.Length);
    }

    /// <summary>
    /// Whether the file that was there already for a place is the torrent's, by its pieces, or <c>null</c> where none was
    /// compared.
    /// </summary>
    public bool? IsTorrents(int place) => _found.TryGetValue(place, out var torrents) ? torrents : null;

    /// <summary>The file that was there already for a place is the torrent's, or isn't.</summary>
    public void SetFound(int place, bool torrents) => _found[place] = torrents;

    /// <summary>It as it's kept.</summary>
    public string Serialize() => JsonSerializer.Serialize(new Kept(Sure.ToBytes(), Unsure.ToBytes(), Complete, _found));

    /// <summary>What was kept of a torrent of so many pieces, or one without any, where nothing was, or it can't be read.</summary>
    public static TorrentProgress Deserialize(string? kept, int pieces)
    {
        var progress = new TorrentProgress(pieces);
        try
        {
            if (kept != null && JsonSerializer.Deserialize<Kept>(kept) is { } read && read.Sure.Length == progress.Sure.LengthInBytes && read.Unsure.Length == progress.Sure.LengthInBytes)
            {
                progress.Complete = read.Complete;
                (progress.Sure, progress.Unsure) = (new BitField(read.Sure, pieces), new BitField(read.Unsure, pieces));
                foreach (var (place, torrents) in read.Found)
                {
                    progress._found[place] = torrents;
                }
            }
        }
        catch (JsonException)
        {
            // Then what's there is looked for and compared
        }
        return progress;
    }

    private sealed record Kept(byte[] Sure, byte[] Unsure, bool Complete, Dictionary<int, bool> Found);
}
