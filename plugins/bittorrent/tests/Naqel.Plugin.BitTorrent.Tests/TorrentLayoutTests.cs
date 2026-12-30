using MonoTorrent;

namespace Naqel.Plugin.BitTorrent.Tests;

/// <summary>
/// Where a torrent's content goes (<see cref="TorrentLayout"/>), and whether its pieces are right (<see cref="PieceChecker"/>),
/// for torrents of version 1, 2 and both.
/// </summary>
public sealed class TorrentLayoutTests : IDisposable
{
    private const int PieceLength = 32 * 1024;

    private readonly string _temp = Path.Combine(Path.GetTempPath(), "NaqelTorrentLayoutTests", Guid.NewGuid().ToString("N"));

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(_temp, recursive: true);

    // Pieces with several files, files of several pieces, of one, of a part of one and of nothing, and one that ends with its piece
    private static readonly (string Path, int Length)[] Lengths =
        [("a.bin", 100_000), ("b.bin", 0), ("c/one.bin", 10), ("c/two.bin", 20_000), ("d.bin", 5), ("e.bin", 2 * PieceLength), ("f.bin", 70_000), ("g.bin", 0), ("h.bin", 1)];

    [Theory]
    [InlineData(TorrentType.V1Only)]
    [InlineData(TorrentType.V1OnlyWithPaddingFiles)]
    [InlineData(TorrentType.V1V2Hybrid)]
    [InlineData(TorrentType.V2Only)]
    public async Task Every_piece_is_made_of_what_the_torrent_hashed_and_says_when_it_isnt_that(TorrentType type)
    {
        var (torrent, contents) = Make(type, Lengths);
        var layout = new TorrentLayout(torrent, chosen: null, fileName: null);
        var checker = new PieceChecker(torrent, layout);

        Assert.True(torrent.PieceCount > 5);
        Assert.All(layout.Needed, Assert.True);
        Assert.Equal(contents.Sum(content => (long)content.Length), layout.Total);
        for (var piece = 0; piece < torrent.PieceCount; piece++)
        {
            Assert.True(await checker.IsRightAsync(piece, Read(contents), Token), $"Piece {piece}");
        }

        // One byte of a file is in one piece, the one the layout says
        foreach (var place in Enumerable.Range(0, contents.Length).Where(place => contents[place].Length > 0))
        {
            foreach (var offset in new[] { 0, contents[place].Length / 2, contents[place].Length - 1 })
            {
                contents[place][offset] ^= 1;
                var wrong = new List<int>();
                for (var piece = 0; piece < torrent.PieceCount; piece++)
                {
                    if (await checker.IsRightAsync(piece, Read(contents), Token) == false)
                    {
                        wrong.Add(piece);
                    }
                }
                contents[place][offset] ^= 1;
                Assert.Equal([layout.PieceAt(place, offset).Piece], wrong);
                Assert.Contains(wrong[0], layout.PiecesOf(place));
                var before = layout.SegmentsOf(wrong[0]).TakeWhile(segment => segment.Place != place).Sum(segment => segment.Length);
                var own = layout.SegmentsOf(wrong[0]).Single(segment => segment.Place == place);
                Assert.Equal(before + offset - own.Start, layout.PieceAt(place, offset).Offset);
            }
        }
        // One that isn't there isn't right either
        Assert.False(await checker.IsRightAsync(0, (_, _, _, _) => Task.FromResult(false), Token));
    }

    [Fact]
    public void Of_files_not_chosen_only_what_chosen_ones_pieces_have_is_kept_one_after_another()
    {
        var (torrent, _) = Make(TorrentType.V1Only, Lengths);
        var places = torrent.Files.Select((file, place) => (Path: file.Path.ToString(), place)).ToDictionary(file => file.Path, file => file.place);
        var chosen = new HashSet<int> { places["d.bin"], places["f.bin"] };

        var layout = new TorrentLayout(torrent, chosen, fileName: null);

        Assert.Equal(chosen.Order(), layout.Wanted);
        Assert.Equal(70_005, layout.Total);
        var kept = new SortedSet<long>();
        for (var piece = 0; piece < torrent.PieceCount; piece++)
        {
            foreach (var (place, start, length) in layout.SegmentsOf(piece))
            {
                var (first, last) = (layout.Locate(place!.Value, start), layout.Locate(place.Value, start + length - 1));
                if (chosen.Contains(place.Value))
                {
                    Assert.True(layout.Needed[piece]);
                    Assert.Equal((place.Value, start), first);
                    continue;
                }
                Assert.Equal(layout.Needed[piece], first != null);
                Assert.Equal(first != null, last != null);
                if (first is { } at)
                {
                    Assert.Equal((TorrentLayout.Parts, at.Position + length - 1), last);
                    Assert.All(Enumerable.Range(0, length), i => Assert.True(kept.Add(at.Position + i), "Two parts are in the same place"));
                }
            }
        }
        // Without gaps, and no more than a piece at each end of what's chosen
        Assert.Equal(kept.Count - 1, kept.Max);
        Assert.InRange(kept.Count, 1, 4 * PieceLength);
        Assert.Contains(false, layout.Needed);
    }

    [Fact]
    public void Files_keep_their_names_below_the_torrents_but_none_is_the_same_as_another()
    {
        Assert.Equal(["album/a.bin", "album/c/A.bin"], new TorrentLayout(Make(TorrentType.V1Only, [("a.bin", 1), ("c/A.bin", 1)]).Torrent, null, null).Paths);
        // Below a name its destination gives it, one of several files is a folder
        Assert.Equal(["mine/album/a.bin", "mine/album/b.bin"], new TorrentLayout(Make(TorrentType.V1Only, [("a.bin", 1), ("b.bin", 1)]).Torrent, null, "mine").Paths);

        var odd = new TorrentLayout(Named("album", "./x.bin", "A.bin", "a.bin", "a (1).bin"), null, null);
        Assert.Equal(["album/_/x.bin", "album/A.bin", "album/a (1).bin", "album/a (1) (1).bin"], odd.Paths);
        Assert.Equal("album/parts", odd.PartsPath);
        Assert.Throws<ArgumentException>(() => Named("album", "../x.bin", "a.bin"));

        var single = Single("film.mkv");
        Assert.Equal(["film.mkv"], new TorrentLayout(single, null, null).Paths);
        Assert.Equal(["other.mkv"], new TorrentLayout(single, null, "other.mkv").Paths);
    }

    private static ReadContent Read(byte[][] contents) => (place, offset, buffer, _) =>
    {
        contents[place].AsMemory((int)offset, buffer.Length).CopyTo(buffer);
        return Task.FromResult(true);
    };

    // A torrent of files with random content, in the order they're given, and that content
    private (Torrent Torrent, byte[][] Contents) Make(TorrentType type, (string Path, int Length)[] files)
    {
        var folder = Path.Combine(_temp, Guid.NewGuid().ToString("N"), "album");
        var random = new Random(42);
        foreach (var (path, length) in files)
        {
            var content = new byte[length];
            random.NextBytes(content);
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(folder, path))!);
            File.WriteAllBytes(Path.Combine(folder, path), content);
        }
        var torrent = Torrent.Load(new TorrentCreator(type) { PieceLength = PieceLength }.Create(new Source(folder, files)).Encode());
        return (torrent, [.. torrent.Files.Select(file => File.ReadAllBytes(Path.Combine(folder, file.Path)))]);
    }

    // Torrents as nobody's file system makes them
    private static Torrent Named(string name, params string[] paths) => Torrent.Load(System.Text.Encoding.ASCII.GetBytes(
        $"d4:infod5:filesl{string.Concat(paths.Select(path => $"d6:lengthi1e4:pathl{string.Concat(path.Split('/').Select(part => $"{part.Length}:{part}"))}ee"))}e4:name{name.Length}:{name}12:piece lengthi16384e6:pieces20:{new string('x', 20)}ee"));

    private static Torrent Single(string name) => Torrent.Load(System.Text.Encoding.ASCII.GetBytes(
        $"d4:infod6:lengthi1e4:name{name.Length}:{name}12:piece lengthi16384e6:pieces20:{new string('x', 20)}ee"));

    // As MonoTorrent's own has the files in whatever order the file system lists them
    private sealed class Source(string folder, (string Path, int Length)[] files) : ITorrentFileSource
    {
        public string TorrentName => Path.GetFileName(folder);

        public IEnumerable<FileMapping> Files => files.Select(file => new FileMapping(Path.Combine(folder, file.Path), file.Path.Replace('/', Path.DirectorySeparatorChar), file.Length));
    }
}
