using MonoTorrent;
using Naqel.Plugins;

namespace Naqel.Plugin.BitTorrent.Tests;

/// <summary>
/// How a torrent's content gets into its files and out of them again (<see cref="TorrentStore"/>), as MonoTorrent writes and
/// reads it, block by block.
/// </summary>
public sealed class TorrentStoreTests
{
    private const int Block = 16 * 1024;
    private const int PieceLength = 8 * Block;

    private readonly MemoryTransferFiles _files = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // Soon, so that no test waits for long
    private static TorrentStoreOptions Quick { get; } = new() { FirstWait = TimeSpan.FromMilliseconds(5), LongestWait = TimeSpan.FromMilliseconds(20), Patience = TimeSpan.FromMilliseconds(300), CloseTime = TimeSpan.FromMilliseconds(300) };

    private static TransferException Gone => new("The server doesn't answer", TransferErrorKind.Network, isTransient: true);

    [Fact]
    public async Task Blocks_that_wait_are_written_together_with_their_neighbours_and_count_once_theyre_there()
    {
        var content = Random(8 * Block);
        await using var store = Store(Quick with { WritesAtOnce = 1 }, content.Length);
        var (writing, go) = Hold("write");
        var first = store.WriteAsync(0, 0, content.AsMemory(0, Block));
        await writing;

        // The blocks as peers send them, in no order
        var others = new[] { 3, 1, 2, 7, 5, 4, 6 }.Select(block => store.WriteAsync(0, block * Block, content.AsMemory(block * Block, Block))).ToList();
        await Task.Delay(50, Token);
        Assert.False(first.IsCompleted);
        Assert.DoesNotContain(others, write => write.IsCompleted);
        go();
        await Task.WhenAll([first, .. others]);

        Assert.Equal([(0, 1), (1, 4), (5, 3)], _files.Log.Where(asked => asked.What == "write").Select(write => (write.Position / Block, write.Length / Block)));
        Assert.True(store.IsDirty);
        Assert.True(await store.FlushAsync(place: null, Token));
        Assert.False(store.IsDirty);
        Assert.Equal(content, _files.ContentOf(Assert.Single(_files.Unfinished)));
    }

    [Fact]
    public async Task So_many_writes_go_at_once()
    {
        await using var store = Store(Quick with { WritesAtOnce = 3, LargestWrite = Block }, 8 * Block);
        var (now, most) = (0, 0);
        _files.Asked = async (what, _, _, token) =>
        {
            if (what == "write")
            {
                InterlockedMax(ref most, Interlocked.Increment(ref now));
                await Task.Delay(20, token);
                Interlocked.Decrement(ref now);
            }
        };
        await Task.WhenAll(Enumerable.Range(0, 8).Select(block => store.WriteAsync(0, block * Block, new byte[Block])));

        Assert.Equal(3, most);
    }

    [Fact]
    public async Task A_server_gone_for_a_moment_is_asked_again()
    {
        var content = Random(2 * Block);
        await using var store = Store(Quick with { Patience = TimeSpan.FromSeconds(30) }, content.Length);
        var fails = 0;
        _files.Asked = (what, _, _, _) => what is "create" or "open" or "write" or "read" && Interlocked.Increment(ref fails) % 3 != 0 ? Task.FromException(Gone) : Task.CompletedTask;

        await store.WriteAsync(0, 0, content.AsMemory(0, Block));
        await store.WriteAsync(0, Block, content.AsMemory(Block));
        var read = new byte[content.Length];
        await store.ReadAsync(0, 0, read);

        Assert.Equal(content, read);
        Assert.Null(store.Failure);
        Assert.True(await store.CloseAsync());
        Assert.Empty(store.Lost);
    }

    [Fact]
    public async Task One_gone_for_longer_fails_the_store_which_says_what_it_lost_and_never_fails_a_write()
    {
        var store = Store(Quick, 3 * PieceLength);
        await store.WriteAsync(0, 0, new byte[Block]);
        Assert.True(await store.FlushAsync(null, Token));
        _files.Asked = (_, _, _, _) => Task.FromException(Gone);

        await store.WriteAsync(0, PieceLength, new byte[Block]).WaitAsync(TimeSpan.FromSeconds(10), Token);
        await store.Failed.WaitAsync(TimeSpan.FromSeconds(10), Token);
        await store.WriteAsync(0, 2 * PieceLength, new byte[Block]);

        Assert.Equal(TransferErrorKind.Network, Assert.IsType<TransferException>(store.Failure).Kind);
        Assert.False(await store.CloseAsync());
        Assert.Equal([1, 2], store.Lost.Order());
        // MonoTorrent takes what it can't read for an error, so the store answers one
        await Assert.ThrowsAnyAsync<Exception>(() => store.ReadAsync(0, 0, new byte[Block]));
        await store.DisposeAsync();
    }

    [Fact]
    public async Task What_a_server_may_have_lost_is_told_by_the_flush_and_keeps_a_file_from_getting_its_name()
    {
        await using var store = Store(Quick, PieceLength);
        await store.WriteAsync(0, 0, new byte[PieceLength]);
        _files.Asked = (what, _, _, _) => what == "flush" ? Task.FromException(Gone) : Task.CompletedTask;

        Assert.False(await store.FlushAsync(0, Token));
        _files.Asked = (_, _, _, _) => Task.CompletedTask;

        // It's there again, but what of it
        Assert.False(await store.FlushAsync(0, Token));
        Assert.False(await store.CompleteAsync(0, Token));
        Assert.NotNull(store.Doubt);
        Assert.Null(store.Failure);
        Assert.Empty(_files.Saved);
        Assert.False(await store.CloseAsync());
    }

    [Fact]
    public async Task A_whole_file_is_flushed_and_closed_before_it_gets_its_name_and_is_only_read_after()
    {
        var content = Random(PieceLength);
        await using var store = Store(Quick, PieceLength);
        await store.WriteAsync(0, 0, content);

        Assert.True(await store.CompleteAsync(0, Token));

        Assert.Equal(["create", "open", "write", "flush", "close", "complete"], _files.Log.Select(asked => asked.What));
        var saved = Assert.Single(_files.Saved);
        Assert.Equal((saved, true), store.FileAt(0));
        Assert.Equal(0, TorrentStore.PlaceOf(saved));
        // A piece it shares with another file comes again, and leaves it alone
        await store.WriteAsync(0, 0, new byte[Block]);
        var read = new byte[PieceLength];
        await store.ReadAsync(0, 0, read);
        Assert.Equal(content, read);
    }

    [Fact]
    public async Task A_file_that_was_there_is_only_compared_and_one_that_differs_says_so()
    {
        var content = Random(PieceLength);
        var found = _files.Put("album/0.bin", [.. content]);
        var store = Store(Quick, PieceLength);
        store.TakeFound(0, found);
        await store.WriteAsync(0, Block, content.AsMemory(Block, Block));
        Assert.Null(store.Failure);
        Assert.DoesNotContain("write", _files.Log.Select(asked => asked.What));
        Assert.True(await store.CompleteAsync(0, Token));
        Assert.Equal(found with { Tag = "0" }, Assert.Single(_files.Saved));
        await store.DisposeAsync();

        store = Store(Quick, PieceLength);
        store.TakeFound(0, found);
        await store.WriteAsync(0, 0, new byte[Block]);
        Assert.Equal(0, Assert.IsType<FoundFileDiffersException>(store.Failure).Place);
        Assert.Equal(content, _files.ContentOf(found));
        await store.DisposeAsync();
    }

    [Fact]
    public async Task What_peers_ask_a_server_for_is_read_ahead_once_and_kept()
    {
        var content = Random(2 * PieceLength);
        await using var store = Store(Quick, new BlockCache(PieceLength), content.Length);
        store.Take(0, _files.Put("album/0.bin", content), whole: true);

        var blocks = await Task.WhenAll(Enumerable.Range(0, 8).Select(async block =>
        {
            var read = new byte[Block];
            await store.ReadAsync(0, block * Block, read);
            return read;
        }));

        Assert.Equal(content[..PieceLength], blocks.SelectMany(block => block));
        // The piece once, however many ask, and nothing again while it's kept
        Assert.Equal([(0L, PieceLength)], Reads());
        await store.ReadAsync(0, Block, new byte[Block]);
        Assert.Single(Reads());
        await store.ReadAsync(0, PieceLength, new byte[Block]);
        Assert.Equal([(0L, PieceLength), (PieceLength, PieceLength)], Reads());
        // There's room for one piece only
        await store.ReadAsync(0, 0, new byte[Block]);
        Assert.Equal(3, Reads().Count);
        // To compare what's there, it's always read
        Assert.True(await store.ReadStoredAsync(0, 0, new byte[Block], Token));
        Assert.Equal(4, Reads().Count);
    }

    [Fact]
    public async Task A_file_shorter_than_it_was_fails_the_store_rather_than_answer_less()
    {
        await using var store = Store(Quick, PieceLength);
        store.Take(0, _files.Put("album/0.bin", new byte[100]), whole: true);

        Assert.False(await store.ReadStoredAsync(0, 0, new byte[Block], Token));
        Assert.Null(store.Failure);
        Assert.Equal(TransferErrorKind.Integrity, (await Assert.ThrowsAsync<TransferException>(() => store.ReadAsync(0, 0, new byte[Block]))).Kind);
        Assert.Equal(TransferErrorKind.Integrity, Assert.IsType<TransferException>(store.Failure).Kind);
    }

    [Fact]
    public async Task No_more_files_are_open_than_may_be_and_none_that_isnt_used()
    {
        await using var store = Store(Quick with { MostOpen = 2, IdleTime = TimeSpan.Zero }, Enumerable.Repeat(PieceLength, 6).ToArray());
        for (var place = 0; place < 6; place++)
        {
            await store.WriteAsync(place, 0, new byte[Block]);
        }

        Assert.Equal((2, 2), (_files.MostOpen, _files.Open));
        // Those it closed to have room were flushed
        Assert.Equal(4, _files.Log.Count(asked => asked.What == "flush"));
        await store.CloseIdleAsync();
        Assert.Equal(2, _files.Open);
        Assert.True(await store.FlushAsync(null, Token));
        await store.CloseIdleAsync();
        Assert.Equal(0, _files.Open);
    }

    [Fact]
    public async Task Closed_it_waits_a_little_for_what_is_written_and_says_what_wasnt()
    {
        var store = Store(Quick with { CloseTime = TimeSpan.FromSeconds(5) }, 2 * PieceLength);
        var (writing, go) = Hold("write");
        var write = store.WriteAsync(0, 0, new byte[Block]);
        await writing;
        var closing = store.CloseAsync();
        await Task.Delay(30, Token);
        go();
        Assert.True(await closing);
        await write;
        Assert.Empty(store.Lost);
        Assert.Equal(0, _files.Open);
        await store.WriteAsync(0, PieceLength, new byte[Block]);
        Assert.Equal([1], store.Lost);
        await store.DisposeAsync();

        store = Store(Quick, 2 * PieceLength);
        (writing, _) = Hold("write");
        write = store.WriteAsync(0, PieceLength, new byte[Block]);
        await writing;
        await store.CloseAsync().WaitAsync(TimeSpan.FromSeconds(10), Token);
        await write;
        Assert.Equal([1], store.Lost);
        await store.DisposeAsync();
    }

    [Fact]
    public async Task Parts_of_files_not_chosen_are_kept_in_a_file_of_their_own_until_theyre_deleted()
    {
        var content = Random(Block);
        // The second file's first piece starts in the first
        await using var store = Store(Quick, null, new HashSet<int> { 1 }, PieceLength + Block, PieceLength);
        await store.WriteAsync(0, 0, new byte[Block]);
        Assert.Empty(_files.Unfinished);
        await store.WriteAsync(0, PieceLength, content);
        await store.WriteAsync(1, 0, content);

        Assert.Equal(["album/parts", "album/1.bin"], _files.Unfinished.Select(file => file.Path));
        Assert.Equal(content, _files.ContentOf(_files.Unfinished[0]));
        var read = new byte[Block];
        await store.ReadAsync(0, PieceLength, read);
        Assert.Equal(content, read);
        await store.DeletePartsAsync(Token);
        Assert.Equal(["album/1.bin"], _files.Unfinished.Select(file => file.Path));
    }

    private TorrentStore Store(TorrentStoreOptions options, params int[] lengths) => Store(options, null, lengths);

    private TorrentStore Store(TorrentStoreOptions options, BlockCache? cache, params int[] lengths) => Store(options, cache, null, lengths);

    // A store of files of the lengths given, called by their places
    private TorrentStore Store(TorrentStoreOptions options, BlockCache? cache, IReadOnlySet<int>? chosen, params int[] lengths)
    {
        var pieces = (lengths.Sum() + PieceLength - 1) / PieceLength;
        var files = string.Concat(lengths.Select((length, place) => $"d6:lengthi{length}e4:pathl5:{place}.binee"));
        var info = lengths.Length == 1
            ? $"d6:lengthi{lengths[0]}e4:name5:0.bin12:piece lengthi{PieceLength}e6:pieces{20 * pieces}:{new string('x', 20 * pieces)}e"
            : $"d5:filesl{files}e4:name5:album12:piece lengthi{PieceLength}e6:pieces{20 * pieces}:{new string('x', 20 * pieces)}e";
        return new TorrentStore(new TorrentLayout(Torrent.Load(System.Text.Encoding.ASCII.GetBytes($"d4:info{info}e")), chosen, null), _files, options, cache);
    }

    private List<(long Position, int Length)> Reads() => [.. _files.Log.Where(asked => asked.What == "read").Select(read => (read.Position, read.Length))];

    // Holds the next thing asked for of a kind until it's let go, and says once it's asked for
    private (Task Asked, Action Go) Hold(string what)
    {
        var (asked, go) = (new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously), new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
        _files.Asked = (now, _, _, token) =>
        {
            if (now != what)
            {
                return Task.CompletedTask;
            }
            asked.TrySetResult();
            return go.Task.WaitAsync(token);
        };
        return (asked.Task, () => go.TrySetResult());
    }

    private static byte[] Random(int length)
    {
        var content = new byte[length];
        new Random(7).NextBytes(content);
        return content;
    }

    private static void InterlockedMax(ref int most, int value)
    {
        for (int before; (before = most) < value && Interlocked.CompareExchange(ref most, value, before) != before;)
        {
        }
    }
}
