using System.Diagnostics;
using MonoTorrent;

namespace Naqel.Plugin.BitTorrent.Tests;

/// <summary>
/// The pieces of a torrent on their way to a storage that takes files only in order (<see cref="PieceBuffer"/>), and a file
/// read out of them as they come (<see cref="BufferedFile"/>), without a torrent running.
/// </summary>
public sealed class PieceBufferTests : IDisposable
{
    private const int PieceLength = 32 * 1024;
    private const int Slots = 4;

    // Ten pieces, the second file's from the middle of the third to the end of the tenth
    private readonly (string Path, byte[] Content)[] _files = [.. new[] { ("a.bin", 80_000), ("b.bin", 10 * PieceLength - 80_000) }.Select((file, seed) =>
    {
        var content = new byte[file.Item2];
        new Random(seed).NextBytes(content);
        return (file.Item1, content);
    })];

    private readonly string _temp = Path.Combine(Path.GetTempPath(), "NaqelPieceBufferTests", Guid.NewGuid().ToString("N"));
    private readonly TorrentLayout _layout;
    private readonly PieceChecker _checker;
    private readonly byte[] _all;

    public PieceBufferTests()
    {
        var torrent = Torrent.Load(Swarm.TorrentOf("album", _files, PieceLength, new Uri("http://127.0.0.1/")));
        _layout = new TorrentLayout(torrent, chosen: null, fileName: null);
        _checker = new PieceChecker(torrent, _layout);
        _all = [.. _files.SelectMany(file => file.Content)];
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private string FilePath => Path.Combine(_temp, "work", "pieces");

    public void Dispose() => Directory.Delete(_temp, recursive: true);

    [Fact]
    public async Task It_has_room_for_as_many_pieces_from_the_first_thats_needed_and_never_takes_more()
    {
        using var buffer = Buffer();
        Assert.Equal((0b11_1111_1111, 0b1111), Missing(buffer));

        foreach (var piece in new[] { 1, 0, 5 })
        {
            await ComeAsync(buffer, piece);
        }

        Assert.Equal((true, true, false), (buffer.Has(0), buffer.Has(1), buffer.Has(5)));
        Assert.Equal((0b11_1111_1100, 0b1100), Missing(buffer));
        Assert.Equal((2 * PieceLength, 2), buffer.ReadyFrom(0, 0, long.MaxValue));

        // The first two went on, so two more may come, in their places
        buffer.MoveOn(2);
        Assert.Equal((0b11_1111_1100, 0b11_1100), Missing(buffer));
        foreach (var piece in new[] { 5, 4, 2, 3 })
        {
            await ComeAsync(buffer, piece);
        }
        Assert.Equal((0b11_1100_0000, 0), Missing(buffer));
        for (var piece = 2; piece < 6; piece++)
        {
            Assert.True(await IsRightAsync(buffer, piece));
        }
        Assert.True(buffer.WentOn(1));
        Assert.False(await buffer.TryReadAsync(1, 0, new byte[10], Token));
        Assert.Equal(Slots * PieceLength, new FileInfo(FilePath).Length);
        Assert.Equal(6, buffer.CountCome());

        // Nothing is needed anymore
        buffer.MoveOn(null);
        buffer.Delete();
        Assert.False(File.Exists(FilePath));
    }

    [Fact]
    public async Task Whats_in_it_is_found_again_by_its_hashes()
    {
        using (var before = Buffer())
        {
            before.MoveOn(3);
            foreach (var piece in new[] { 3, 5, 6 })
            {
                await ComeAsync(before, piece);
            }
        }
        // One of them is spoiled meanwhile, where it was
        using (var file = File.OpenHandle(FilePath, FileMode.Open, FileAccess.Write))
        {
            RandomAccess.Write(file, [1, 2, 3], 5 % Slots * PieceLength + 100);
        }

        using var buffer = Buffer();
        buffer.MoveOn(3);
        await buffer.FindAsync(Token);

        Assert.Equal((0b11_1011_0000, 0b11_0000), Missing(buffer));
        Assert.True(await IsRightAsync(buffer, 6));
    }

    [Fact]
    public async Task Going_back_keeps_what_there_is_room_for()
    {
        using var buffer = Buffer();
        buffer.MoveOn(4);
        foreach (var piece in new[] { 4, 5, 6, 7 })
        {
            await ComeAsync(buffer, piece);
        }

        buffer.GoBack(2);

        Assert.Equal((0b11_1100_1100, 0b1100), Missing(buffer));
        Assert.True(await IsRightAsync(buffer, 4) && await IsRightAsync(buffer, 5));
    }

    [Fact]
    public async Task What_isnt_wanted_doesnt_come()
    {
        using var buffer = Buffer();
        buffer.Want(1, wanted: false);

        Assert.Equal((0b11_1111_1101, 0b1101), Missing(buffer));
        Assert.True(buffer.IsMissing);
        for (var piece = 0; piece < 10; piece++)
        {
            buffer.Want(piece, wanted: false);
        }
        Assert.False(buffer.IsMissing);
        await buffer.FindAsync(Token);
    }

    [Fact]
    public async Task A_file_is_read_as_its_pieces_come_and_makes_room_for_the_next_where_the_buffer_cant_hold_it()
    {
        using var buffer = Buffer();
        var (small, large) = (new BufferedFile(buffer, _layout, 0, new TorrentRunOptions()), new BufferedFile(buffer, _layout, 1, new TorrentRunOptions()));
        // Half the buffer's pieces are 2, and it has 3
        Assert.False((await small.GetInfoAsync(Token)).IsRepeatable);
        var info = await large.GetInfoAsync(Token);
        Assert.Equal((_files[1].Content.Length, false, true), (info.Length, info.IsRepeatable, info.MayPause));

        var coming = Task.Run(async () =>
        {
            // Whichever there's room for, the last first
            for (var version = 0; buffer.IsMissing;)
            {
                var changed = buffer.Changed;
                var (missing, open) = (new BitField(10), new BitField(10));
                version = buffer.GetMissing(version - 1, missing, open);
                if (Enumerable.Range(0, 10).LastOrDefault(piece => open[piece], -1) is >= 0 and var piece)
                {
                    await ComeAsync(buffer, piece);
                }
                else
                {
                    await changed.WaitAsync(Token);
                }
            }
        }, Token);
        Assert.Equal(_files[0].Content, await ReadAsync(small));
        Assert.Equal(_files[1].Content, await ReadAsync(large));

        await coming;
        Assert.Equal(Slots * PieceLength, new FileInfo(FilePath).Length);
    }

    [Fact]
    public async Task While_a_piece_is_missing_a_little_is_kept_back_and_goes_on_bit_by_bit()
    {
        using var buffer = Buffer();
        await ComeAsync(buffer, 0);
        await ComeAsync(buffer, 1);
        var options = new TorrentRunOptions { Reserve = 10_000, ReserveInterval = TimeSpan.FromMilliseconds(200), ReserveStep = 1000 };
        using var read = await new BufferedFile(buffer, _layout, 0, options).OpenReadAsync(new ReadRequest(ByteRange.All), Token);
        var content = new byte[_files[0].Content.Length];
        var done = 0;
        while (done < 2 * PieceLength - 10_000)
        {
            done += await read.Content.ReadAsync(content.AsMemory(done), Token);
        }
        Assert.Equal(2 * PieceLength - 10_000, done);

        for (var steps = 0; steps < 2; steps++)
        {
            var waiting = Stopwatch.StartNew();
            Assert.Equal(1000, await read.Content.ReadAsync(content.AsMemory(done), Token));
            Assert.InRange(waiting.ElapsedMilliseconds, 100, long.MaxValue);
            done += 1000;
        }
        Assert.Equal(2, buffer.AwaitedFor(TimeSpan.Zero));

        // The rest goes on at once with it
        await ComeAsync(buffer, 2);
        for (int count; (count = await read.Content.ReadAsync(content.AsMemory(done), Token)) > 0;)
        {
            done += count;
        }
        Assert.Equal(_files[0].Content, content);
    }

    [Fact]
    public async Task A_piece_that_isnt_there_as_it_came_never_goes_on()
    {
        using var buffer = Buffer();
        foreach (var piece in new[] { 0, 1, 2 })
        {
            await ComeAsync(buffer, piece);
        }
        Spoil(1, 100);
        var spoiled = new BufferedFile(buffer, _layout, 0, new TorrentRunOptions());

        using var read = await spoiled.OpenReadAsync(new ReadRequest(ByteRange.All), Token);
        var content = new byte[PieceLength];
        await read.Content.ReadExactlyAsync(content, Token);
        Assert.Equal(_all[..PieceLength], content);
        var error = await Assert.ThrowsAsync<TransferException>(async () => await read.Content.ReadExactlyAsync(content, Token));

        Assert.Equal((TransferErrorKind.Integrity, 1), (error.Kind, spoiled.Spoiled));
    }

    [Fact]
    public async Task A_piece_thats_spoiled_while_it_goes_on_never_goes_on_whole()
    {
        using var buffer = Buffer();
        foreach (var piece in new[] { 0, 1, 2 })
        {
            await ComeAsync(buffer, piece);
        }
        var spoiled = new BufferedFile(buffer, _layout, 0, new TorrentRunOptions());
        using var read = await spoiled.OpenReadAsync(new ReadRequest(ByteRange.All), Token);
        var content = new byte[PieceLength];
        await read.Content.ReadExactlyAsync(content.AsMemory(0, 1000), Token);

        // It was compared, and most of it is read later
        Spoil(0, 20_000);
        var error = await Assert.ThrowsAsync<TransferException>(async () => await read.Content.ReadExactlyAsync(content.AsMemory(1000), Token));

        Assert.Equal((TransferErrorKind.Integrity, 0), (error.Kind, spoiled.Spoiled));
    }

    [Fact]
    public async Task A_piece_thats_spoiled_between_two_files_that_share_it_is_noticed_as_the_second_goes_on()
    {
        using var buffer = Buffer();
        foreach (var piece in new[] { 0, 1, 2, 3 })
        {
            await ComeAsync(buffer, piece);
        }
        var second = new BufferedFile(buffer, _layout, 1, new TorrentRunOptions());
        using var read = await second.OpenReadAsync(new ReadRequest(ByteRange.All), Token);
        Assert.Equal(_files[0].Content, await ReadAsync(new BufferedFile(buffer, _layout, 0, new TorrentRunOptions())));

        // In what the second file has of the third piece
        Spoil(2, 80_000 % PieceLength + 100);
        var error = await Assert.ThrowsAsync<TransferException>(async () => await read.Content.ReadExactlyAsync(new byte[3 * PieceLength - 80_000], Token));

        Assert.Equal((TransferErrorKind.Integrity, 2), (error.Kind, second.Spoiled));
    }

    [Fact]
    public async Task Where_its_file_cant_be_made_it_says_so_and_fails_no_write()
    {
        Directory.CreateDirectory(_temp);
        File.WriteAllText(Path.Combine(_temp, "work"), "");
        using var buffer = Buffer();

        var error = await Assert.ThrowsAsync<TransferException>(() => buffer.FindAsync(Token));
        Assert.StartsWith("The torrent's buffer in Naqel's work folder can't be used", error.Message, StringComparison.Ordinal);
        await ComeAsync(buffer, 0);
        Assert.Equal((error.Message, false), (buffer.Failure?.Message, buffer.Has(0)));
    }

    // With all pieces wanted
    private PieceBuffer Buffer()
    {
        Directory.CreateDirectory(_temp);
        var buffer = new PieceBuffer(_layout, _checker, FilePath, Slots * PieceLength);
        Assert.Equal(Slots, buffer.Slots);
        for (var piece = 0; piece < 10; piece++)
        {
            buffer.Want(piece, wanted: true);
        }
        return buffer;
    }

    private async Task ComeAsync(PieceBuffer buffer, int piece)
    {
        await buffer.WriteAsync(piece, 0, _all.AsMemory(piece * PieceLength, PieceLength));
        buffer.Add(piece);
    }

    // As a disk may, without anyone writing to it
    private void Spoil(int piece, int offset)
    {
        using var file = File.OpenHandle(FilePath, FileMode.Open, FileAccess.Write, FileShare.ReadWrite);
        RandomAccess.Write(file, [1, 2, 3], piece % Slots * PieceLength + offset);
    }

    private static async Task<bool> IsRightAsync(PieceBuffer buffer, int piece) => (await buffer.CompareAsync(piece, piece < 2 ? 0 : 1, Token)).IsRight;

    // The pieces to come, and those there's room for, each a bit
    private static (int Missing, int Open) Missing(PieceBuffer buffer)
    {
        var (missing, open) = (new BitField(10), new BitField(10));
        buffer.GetMissing(0, missing, open);
        return (Bits(missing), Bits(open));

        static int Bits(BitField field) => Enumerable.Range(0, field.Length).Sum(bit => field[bit] ? 1 << bit : 0);
    }

    private static async Task<byte[]> ReadAsync(BufferedFile file)
    {
        using var read = await file.OpenReadAsync(new ReadRequest(ByteRange.All), Token);
        using var content = new MemoryStream();
        await read.Content.CopyToAsync(content, Token);
        return content.ToArray();
    }
}
