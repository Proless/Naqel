using MonoTorrent;
using Naqel.Storage;

namespace Naqel.Plugin.BitTorrent;

/// <summary>
/// Where a torrent's content goes: its files as the transfer saves them, those chosen of them, and which piece is in which of
/// them. A piece can hold the end of one file and the start of the next, so of a file that isn't chosen, what's in the
/// pieces of a chosen one is kept too, one after another in a file of its own (<see cref="Parts"/>).
/// </summary>
internal sealed class TorrentLayout
{
    /// <summary>The place of the file that has the parts of files not chosen, in the torrent's files.</summary>
    public const int Parts = -1;

    private readonly Torrent _torrent;
    private readonly bool _alignsFiles;
    // For a file that isn't chosen, where what's kept of it goes in the parts, by where it is in the file
    private readonly Dictionary<int, List<(long Start, long Length, long Position)>> _parts = [];

    /// <summary>The layout of a torrent.</summary>
    /// <param name="torrent">The torrent</param>
    /// <param name="chosen">The places of the files to download, or <c>null</c> for all</param>
    /// <param name="fileName">The name the transfer's destination gives a file, if it does</param>
    public TorrentLayout(Torrent torrent, IReadOnlySet<int>? chosen, string? fileName)
    {
        _torrent = torrent;
        // Without version 1's hashes, each file starts a piece of its own, which the offsets don't say
        _alignsFiles = torrent.InfoHashes.V1 == null;
        Wanted = [.. Enumerable.Range(0, torrent.Files.Count).Where(place => chosen?.Contains(place) != false)];
        Paths = PathsOf(torrent, fileName, out var folder);
        PartsPath = RelativePath.Combine(folder, "parts");
        Needed = new bool[torrent.PieceCount];
        foreach (var place in Wanted.Where(place => torrent.Files[place].Length > 0))
        {
            Array.Fill(Needed, true, torrent.Files[place].StartPieceIndex, torrent.Files[place].PieceCount);
        }
        Total = Wanted.Sum(place => torrent.Files[place].Length);
        PlaceParts();
    }

    /// <summary>The places of the files that are downloaded, in the torrent's order.</summary>
    public IReadOnlyList<int> Wanted { get; }

    /// <summary>The path each of the torrent's files gets in the transfer, by its place.</summary>
    public IReadOnlyList<string> Paths { get; }

    /// <summary>The path the file with the parts of files not chosen would get.</summary>
    public string PartsPath { get; }

    /// <summary>Whether each of the pieces has something of a file that's downloaded.</summary>
    public bool[] Needed { get; }

    /// <summary>How many bytes are downloaded, once all are.</summary>
    public long Total { get; }

    /// <summary>How long a piece is, but for the last.</summary>
    public int PieceLength => _torrent.PieceLength;

    /// <summary>How long a file is, by its place.</summary>
    public long LengthOf(int place) => _torrent.Files[place].Length;

    /// <summary>The pieces a file has something in, by its place; none for an empty one.</summary>
    public IEnumerable<int> PiecesOf(int place) =>
        _torrent.Files[place] is { Length: > 0 } file ? Enumerable.Range(file.StartPieceIndex, file.PieceCount) : [];

    /// <summary>The piece that has the byte of a file at <paramref name="offset"/>, and where in the piece that is.</summary>
    public (int Piece, long Offset) PieceAt(int place, long offset)
    {
        var file = _torrent.Files[place];
        var within = _alignsFiles ? file.StartPieceIndex * (long)PieceLength + offset : file.OffsetInTorrent + offset;
        return ((int)(within / PieceLength), within % PieceLength);
    }

    /// <summary>
    /// What a piece is made of, in order: a range of a file, by its place, or as many zeros, where the torrent has the next
    /// file start a piece.
    /// </summary>
    public IEnumerable<(int? Place, long Start, int Length)> SegmentsOf(int piece)
    {
        var start = piece * (long)PieceLength;
        var end = _alignsFiles ? start + PieceLength : Math.Min(start + PieceLength, _torrent.Size);
        for (var place = FirstIn(piece); place < _torrent.Files.Count && _torrent.Files[place].StartPieceIndex <= piece; place++)
        {
            var file = _torrent.Files[place];
            if (file.Length == 0)
            {
                continue;
            }
            var first = _alignsFiles ? file.StartPieceIndex * (long)PieceLength : file.OffsetInTorrent;
            var (from, to) = (Math.Max(start, first), Math.Min(end, first + file.Length));
            if (from < to)
            {
                yield return (place, from - first, (int)(to - from));
            }
            var (zeros, last) = (Math.Max(start, first + file.Length), Math.Min(end, first + file.Length + file.Padding));
            if (!_alignsFiles && zeros < last)
            {
                yield return (null, 0, (int)(last - zeros));
            }
        }
    }

    /// <summary>
    /// The file that has what a file of the torrent has at <paramref name="offset"/>, by its place or <see cref="Parts"/>, and
    /// where; <c>null</c> for what isn't kept.
    /// </summary>
    public (int Place, long Position)? Locate(int place, long offset)
    {
        if (!_parts.TryGetValue(place, out var parts))
        {
            return (place, offset);
        }
        foreach (var (start, length, position) in parts)
        {
            if (offset >= start && offset < start + length)
            {
                return (Parts, position + offset - start);
            }
        }
        return null;
    }

    // What's in needed pieces of the files that aren't chosen: at most a piece's length at either end of each
    private void PlaceParts()
    {
        var position = 0L;
        foreach (var place in Enumerable.Range(0, _torrent.Files.Count).Except(Wanted))
        {
            var kept = _parts[place] = [];
            var file = _torrent.Files[place];
            if (file.Length == 0)
            {
                continue;
            }
            foreach (var piece in new[] { file.StartPieceIndex, file.EndPieceIndex }.Distinct().Where(piece => Needed[piece]))
            {
                var (_, start, length) = SegmentsOf(piece).Single(segment => segment.Place == place);
                kept.Add((start, length, position));
                position += length;
            }
        }
    }

    // The first file with something in a piece
    private int FirstIn(int piece)
    {
        var (low, high) = (0, _torrent.Files.Count - 1);
        while (low < high)
        {
            var middle = (low + high) / 2;
            if (_torrent.Files[middle].EndPieceIndex < piece)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }
        // Empty files between others say the piece of the one before or after them
        while (low > 0 && _torrent.Files[low - 1].EndPieceIndex >= piece)
        {
            low--;
        }
        return low;
    }

    // One file goes where the transfer goes, under the name its destination may give it, and several into a folder of the
    // torrent's name; in a folder, names that only differ in their case get a number, as not every storage keeps both
    private static string[] PathsOf(Torrent torrent, string? fileName, out string folder)
    {
        folder = "";
        if (torrent.Files.Count == 1)
        {
            return [fileName ?? SafePath(torrent.Files[0].Path)];
        }
        var root = folder = RelativePath.Combine(fileName ?? "", SafePath(torrent.Name));
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return [.. torrent.Files.Select(file =>
        {
            var wanted = RelativePath.Combine(root, SafePath(file.Path));
            var path = wanted;
            for (var number = 1; !taken.Add(path); number++)
            {
                path = StorageFileNames.WithNumber(wanted, number);
            }
            return path;
        })];
    }

    // As the torrent has it, but never a way out of the transfer's folder
    private static string SafePath(string path)
    {
        var segments = path.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries).Select(segment => segment is "." or ".." ? "_" : segment).ToList();
        return segments.Count == 0 ? "_" : string.Join('/', segments);
    }
}
