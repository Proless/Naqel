extern alias smb;

using Naqel.Core.Tests.Fakes;
using Naqel.Files;
using Naqel.Storage;
using smb::Naqel.Smb;

namespace Naqel.Core.Tests.Storage;

/// <summary>
/// What every storage guarantees about the files it's given: many transfers of one file at once each end up whole, a
/// failure leaves what was there, an answer that's lost doesn't make a second file, and content that got lost on the way
/// to the disk is noticed, also after a power cut. <see cref="PropertyTests.WholeFilePropertyTests"/> goes through these
/// at random.
/// </summary>
public sealed class WholeFileTests
{
    private static readonly TransferOptions Options = new()
    {
        MaxConnections = 3,
        MinSplitPartSize = 20_000,
        BufferSize = 4_000,
        // Enough for connections that break all the time, however busy the machine
        Retry = new RetryPolicy { MaxRetries = 1_000, InitialDelay = TimeSpan.Zero, Jitter = false }
    };

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public static TheoryData<StorageKind> Storages => [StorageKind.Folder, StorageKind.WebDav, StorageKind.Sftp, StorageKind.Smb];

    public static TheoryData<StorageKind, WriteMode> StoragesAndModes
    {
        get
        {
            var data = new TheoryData<StorageKind, WriteMode>();
            foreach (var kind in new[] { StorageKind.Folder, StorageKind.WebDav, StorageKind.Sftp, StorageKind.Smb })
            {
                data.Add(kind, WriteMode.Overwrite);
                data.Add(kind, WriteMode.KeepBoth);
                data.Add(kind, WriteMode.Fail);
            }
            return data;
        }
    }

    // Different at every place for each number, so a mixed file is none of them
    private static byte[] Content(int number, int length) => [.. Enumerable.Range(0, length).Select(i => (byte)(i * 7 + number * 19 + i / 251))];

    // Lets the others run between reads, as a network does
    private static MemorySource Source(byte[] content) => new(content) { WrapContent = (_, _, stream) => new SlowStream(stream, TimeSpan.Zero) };

    [Theory]
    [MemberData(nameof(StoragesAndModes))]
    public async Task Many_transfers_of_one_file_at_once_each_end_up_whole(StorageKind kind, WriteMode mode)
    {
        using var under = new StorageUnderTest(kind);
        var contents = Enumerable.Range(0, 12).Select(number => Content(number, 60_000 + number * 5_000)).ToList();
        using var done = new CancellationTokenSource();
        var breaking = Task.Run(async () =>
        {
            while (!done.IsCancellationRequested)
            {
                await Task.Delay(5, Token);
                under.BreakConnections();
            }
        }, Token);

        var results = await Task.WhenAll(contents.Select(content => Task.Run(async () =>
        {
            try
            {
                return (await Transfer.From(Source(content)).To(under.Storage.OpenWrite("film.bin", mode, null)).WithOptions(Options).RunAsync(cancellationToken: Token)).TargetMetadata[StorageMetadata.Path];
            }
            catch (TransferFailedException ex) when (ex.Error.Kind == TransferErrorKind.AlreadyExists)
            {
                return null;
            }
        }, Token)));
        done.Cancel();
        await breaking;

        // Also the partial files of those refused, which nothing went wrong with
        var files = under.Files();
        Assert.All(files.Values, content => Assert.Contains(contents, one => one.SequenceEqual(content)));
        switch (mode)
        {
            case WriteMode.KeepBoth:
                Assert.Equal(contents.Count, files.Count);
                Assert.All(contents.Zip(results, (content, path) => (content, path)), one => Assert.Equal(one.content, files[one.path!]));
                break;
            case WriteMode.Overwrite:
                Assert.Equal(["film.bin"], files.Keys);
                Assert.All(results, path => Assert.Equal("film.bin", path));
                break;
            default:
                Assert.Equal(["film.bin"], files.Keys.Where(path => !StorageFileNames.IsPartial(path)));
                Assert.Equal(contents[Array.FindIndex(results, path => path != null)], files["film.bin"]);
                Assert.Single(results, path => path != null);
                break;
        }
    }

    [Theory]
    [MemberData(nameof(Storages))]
    public async Task Files_moved_to_the_name_a_transfer_takes_at_the_same_moment_are_all_kept(StorageKind kind)
    {
        for (var round = 0; round < 20; round++)
        {
            using var under = new StorageUnderTest(kind);
            var contents = Enumerable.Range(0, 6).Select(number => Content(number, 2_000)).ToList();
            foreach (var number in Enumerable.Range(3, 3))
            {
                under.Put($"other {number}.bin", contents[number]);
            }

            await Task.WhenAll(Enumerable.Range(0, 6).Select(number => Task.Run(async () =>
            {
                if (number < 3)
                {
                    await Transfer.From(Source(contents[number])).To(under.Storage.OpenWrite("new/film.bin", WriteMode.KeepBoth, null)).WithOptions(Options).RunAsync(cancellationToken: Token);
                    return;
                }
                try
                {
                    var file = await under.Storage.GetAsync($"other {number}.bin", Token);
                    await ((IStorageMove)under.Storage).MoveAsync(file!, "new/film.bin", Token);
                }
                catch (TransferException ex) when (ex.Kind == TransferErrorKind.AlreadyExists)
                {
                    // Then it stays where it is
                }
            }, Token)));

            var files = under.Files();
            Assert.Equal(6, files.Count);
            Assert.All(contents, content => Assert.Contains(files.Values, file => file.SequenceEqual(content)));
        }
    }

    [Theory]
    [MemberData(nameof(Storages))]
    public async Task A_transfer_that_fails_leaves_the_file_it_was_to_replace(StorageKind kind)
    {
        using var under = new StorageUnderTest(kind);
        under.Put("film.bin", [1, 2, 3]);
        var source = new MemorySource(Content(1, 50_000)) { WrapContent = (_, _, stream) => new FailingStream(stream, 30_000, () => new IOException("The connection was reset")) };

        await Assert.ThrowsAsync<TransferFailedException>(() => Transfer.From(source).To(under.Storage.OpenWrite("film.bin", WriteMode.Overwrite, null))
            .WithOptions(Options with { MaxConnections = 1, Retry = RetryPolicy.None, DiscardPartialOnFailure = true }).RunAsync(cancellationToken: Token));

        Assert.Equal([1, 2, 3], Assert.Single(under.Files(), file => file.Key == "film.bin").Value);
        Assert.Single(under.Files());
    }

    [Theory]
    [InlineData(StorageKind.WebDav, WriteMode.KeepBoth)]
    [InlineData(StorageKind.WebDav, WriteMode.Fail)]
    [InlineData(StorageKind.Sftp, WriteMode.KeepBoth)]
    [InlineData(StorageKind.Sftp, WriteMode.Fail)]
    [InlineData(StorageKind.Smb, WriteMode.KeepBoth)]
    [InlineData(StorageKind.Smb, WriteMode.Fail)]
    public async Task A_file_whose_new_names_answer_was_lost_is_there_once(StorageKind kind, WriteMode mode)
    {
        using var under = new StorageUnderTest(kind);
        var content = Content(1, 50_000);
        Assert.SkipUnless(under.LoseRenameAnswer(), "A real server answers");

        var result = await Transfer.From(new MemorySource(content)).To(under.Storage.OpenWrite("film.bin", mode, null)).WithOptions(Options).RunAsync(cancellationToken: Token);

        Assert.Equal(1, result.Retries);
        Assert.Equal("film.bin", result.TargetMetadata[StorageMetadata.Path]);
        Assert.Equal(content, Assert.Single(under.Files(), file => file.Key == "film.bin").Value);
        Assert.Single(under.Files());
    }

    [Theory]
    [MemberData(nameof(Storages))]
    public async Task A_file_thats_shorter_than_what_was_written_never_gets_its_name(StorageKind kind)
    {
        using var under = new StorageUnderTest(kind);
        var content = Content(1, 9_000);
        await using var session = await under.Storage.OpenWrite("film.bin", WriteMode.Overwrite, null).OpenAsync(new TargetOpenRequest(new SourceInfo { Length = content.Length }), Token);
        await session.WritePartAsync(ByteRange.All, new MemoryStream(content), Token);
        under.Put(Assert.Single(under.Files()).Key, Content(1, 8_999));

        var failed = await Assert.ThrowsAsync<TransferException>(() => session.CompleteAsync(Token));

        Assert.Equal(TransferErrorKind.Integrity, failed.Kind);
        Assert.False(failed.IsTransient);
        await session.AbortAsync(Token);
        Assert.Empty(under.Files());
    }

    [Theory]
    [MemberData(nameof(Storages))]
    public async Task What_a_storage_spoiled_is_found_by_reading_it_back_and_written_again(StorageKind kind)
    {
        using var under = new StorageUnderTest(kind);
        var content = Content(1, 100_000);
        under.Put("film.bin", [1, 2, 3]);
        var target = new ReadBackTarget(under.Storage.OpenWrite("film.bin", WriteMode.Overwrite, null), read =>
        {
            if (read == 0)
            {
                Spoil(under);
            }
            return null;
        });
        var source = new MemorySource(content);

        var result = await Transfer.From(source).To(target).WithOptions(Options with { ReadBack = true, ReadBackBlockSize = 10_000 }).RunAsync(cancellationToken: Token);

        Assert.True(result.ReadBack);
        Assert.Equal(content, Assert.Single(under.Files()).Value);
        // Only the block that differs where any range can be written, else all of it
        if (target.Capabilities.ParallelParts)
        {
            Assert.Equal((50_000, 10_000), (source.Reads.Last().Range.Start, source.Reads.Last().Range.Length));
            Assert.Single(source.Reads, read => read.Range.Start == 0);
        }
        else
        {
            Assert.Equal([0, 0], source.Reads.Select(read => read.Range.Start));
        }
    }

    [Theory]
    [MemberData(nameof(Storages))]
    public async Task Content_a_storage_spoils_each_time_never_replaces_the_file_thats_there(StorageKind kind)
    {
        using var under = new StorageUnderTest(kind);
        under.Put("film.bin", [1, 2, 3]);
        var target = new ReadBackTarget(under.Storage.OpenWrite("film.bin", WriteMode.Overwrite, null), _ =>
        {
            Spoil(under);
            return null;
        });

        var failed = await Assert.ThrowsAsync<TransferFailedException>(() => Transfer.From(new MemorySource(Content(1, 100_000))).To(target)
            .WithOptions(Options with { MaxConnections = 1, ReadBack = true, ReadBackBlockSize = 200_000 }).RunAsync(cancellationToken: Token));

        Assert.Equal((TransferErrorKind.Integrity, TransferSide.Target), (failed.Error.Kind, failed.Side));
        Assert.Equal(2, target.Reads);
        Assert.Equal([1, 2, 3], Assert.Single(under.Files()).Value);
    }

    // As a disk or a server does that changes something of what's written to it
    private static void Spoil(StorageUnderTest under)
    {
        var partial = Assert.Single(under.Files(), file => file.Key != "film.bin");
        partial.Value[54_321] ^= 1;
        under.Put(partial.Key, partial.Value);
    }

    [Theory]
    [MemberData(nameof(Storages))]
    public async Task Reading_back_that_breaks_off_goes_on_where_it_was(StorageKind kind)
    {
        using var under = new StorageUnderTest(kind);
        var content = Content(1, 100_000);
        var target = new ReadBackTarget(under.Storage.OpenWrite("film.bin", WriteMode.Overwrite, null), read =>
            read < 2 ? stream => new FailingStream(stream, 30_000, () => new IOException("The connection was reset")) : null);
        var source = new MemorySource(content);

        var result = await Transfer.From(source).To(target).WithOptions(Options with { MaxConnections = 1, ReadBack = true }).RunAsync(cancellationToken: Token);

        Assert.True(result.ReadBack);
        Assert.Equal(3, target.Reads);
        Assert.Single(source.Reads);
        Assert.Equal(content, Assert.Single(under.Files()).Value);
    }

    [Theory]
    [MemberData(nameof(Storages))]
    public async Task A_name_with_no_room_for_more_is_written_and_kept_beside_another(StorageKind kind)
    {
        using var under = new StorageUnderTest(kind);
        // 237 bytes are the most a name has after it's made safe, 2 for each é
        var name = string.Concat(Enumerable.Repeat("é", 116)) + ".txt";
        var first = await Transfer.From(new MemorySource([1])).To(under.Storage.OpenWrite(name, WriteMode.KeepBoth, null)).RunAsync(cancellationToken: Token);
        var second = await Transfer.From(new MemorySource([2])).To(under.Storage.OpenWrite(name, WriteMode.KeepBoth, null)).RunAsync(cancellationToken: Token);

        Assert.Equal([1], under.Files()[first.TargetMetadata[StorageMetadata.Path]]);
        Assert.Equal([2], under.Files()[second.TargetMetadata[StorageMetadata.Path]]);
        Assert.Equal(name.Replace(".txt", " (1).txt"), second.TargetMetadata[StorageMetadata.Path]);
    }

    [Theory]
    [InlineData("as the system can")]
    [InlineData("by linking")]
    [InlineData("by claiming")]
    public async Task Of_many_files_that_take_a_name_at_the_same_moment_one_gets_it(string way)
    {
        Assert.SkipWhen(way != "as the system can" && OperatingSystem.IsWindows(), "Windows renames without replacing by itself, so nothing else is tried there");
        using var temp = new TempDirectory();
        const int Files = 6;
        // As close together as can be, often enough for one to come between another's looking and renaming
        for (var round = 0; round < 300; round++)
        {
            var wanted = temp.File($"wanted {round}.bin");
            using var start = new Barrier(Files);
            var outcomes = await Task.WhenAll(Enumerable.Range(0, Files).Select(number => Task.Factory.StartNew(() =>
            {
                var own = temp.File($"{round} {number}.bin");
                File.WriteAllBytes(own, [(byte)number]);
                Assert.True(start.SignalAndWait(TimeSpan.FromSeconds(30)));
                return way switch
                {
                    "by linking" => AtomicFile.MoveByLinking(own, wanted),
                    "by claiming" => AtomicFile.MoveByClaiming(own, wanted),
                    _ => AtomicFile.Move(own, wanted, replace: false)
                };
            }, Token, TaskCreationOptions.LongRunning, TaskScheduler.Default)));

            var winner = Assert.Single(Enumerable.Range(0, Files), number => outcomes[number] == AtomicFile.Outcome.Moved);
            Assert.Equal([(byte)winner], File.ReadAllBytes(wanted));
            Assert.All(outcomes.Where((_, number) => number != winner), outcome => Assert.Equal(AtomicFile.Outcome.NameTaken, outcome));
            Assert.Equal(Files - 1, Directory.GetFiles(temp.Path, $"{round} *.bin").Length);
        }
    }

    [Fact]
    public async Task Moving_and_copying_many_files_to_one_name_at_once_loses_none()
    {
        using var temp = new TempDirectory();
        var storage = new FileStorage(temp.Path);
        for (var number = 0; number < 40; number++)
        {
            File.WriteAllBytes(temp.File($"{number}.bin"), Content(number, 1_000));
        }

        var done = await Task.WhenAll(Enumerable.Range(0, 40).Select(number => Task.Run(async () =>
        {
            var item = (await storage.GetAsync($"{number}.bin", Token))!;
            try
            {
                await (number % 2 == 0 ? (Task)storage.MoveAsync(item, "one.bin", Token) : Transfer.From(storage.OpenRead(item)).To(storage.OpenWrite("one.bin", WriteMode.Fail, null)).RunAsync(cancellationToken: Token));
                return true;
            }
            catch (TransferException ex) when (ex.Kind == TransferErrorKind.AlreadyExists)
            {
                return false;
            }
        }, Token)));

        var winner = Assert.Single(Enumerable.Range(0, 40), number => done[number]);
        Assert.Equal(Content(winner, 1_000), File.ReadAllBytes(temp.File("one.bin")));
        Assert.All(Enumerable.Range(0, 40).Where(number => number != winner), number => Assert.Equal(Content(number, 1_000), File.ReadAllBytes(temp.File($"{number}.bin"))));
        Assert.Equal(winner % 2 == 0 ? 40 : 41, Directory.GetFiles(temp.Path, "*.bin").Length);
    }

    #region Power

    private static SmbStorage Share(FakeSmbServer server, TimeSpan flushInterval) =>
        new(new SmbOptions("nas.local", "media", "me", "secret"), server.ConnectAsync) { FlushInterval = flushInterval };

    [Fact]
    public async Task A_part_goes_back_to_what_was_flushed_when_the_server_lost_the_rest()
    {
        var server = new FakeSmbServer();
        using var storage = Share(server, TimeSpan.FromHours(1));
        var content = Content(1, 60_000);
        var source = new MemorySource(content);
        server.AfterWrite = writes =>
        {
            if (writes == 9)
            {
                server.LosePower();
            }
        };

        await Transfer.From(source).To(storage.OpenWrite("film.bin", WriteMode.Overwrite, null)).WithOptions(Options with { MaxConnections = 1 }).RunAsync(cancellationToken: Token);

        Assert.Equal(content, server.FileAt("film.bin"));
        // Nothing was flushed yet, so all of it was sent again
        Assert.Equal([0, 0], source.Reads.Select(read => read.Range.Start));
    }

    [Fact]
    public async Task What_was_flushed_isnt_sent_again()
    {
        var server = new FakeSmbServer();
        using var storage = Share(server, TimeSpan.Zero);
        var content = Content(1, 60_000);
        var source = new MemorySource(content);
        server.AfterWrite = writes =>
        {
            if (writes == 9)
            {
                server.LosePower();
            }
        };

        await Transfer.From(source).To(storage.OpenWrite("film.bin", WriteMode.Overwrite, null)).WithOptions(Options with { MaxConnections = 1 }).RunAsync(cancellationToken: Token);

        Assert.Equal(content, server.FileAt("film.bin"));
        // The ninth write of 4,000 bytes was lost
        Assert.Equal([0, 32_000], source.Reads.Select(read => read.Range.Start));
    }

    [Fact]
    public async Task A_checkpoint_taken_while_a_file_is_written_counts_only_what_was_flushed()
    {
        var server = new FakeSmbServer();
        using var storage = Share(server, TimeSpan.FromHours(1));
        var content = Content(1, 60_000);
        StallingStream? stalling = null;
        var source = new MemorySource(content) { WrapContent = (_, _, stream) => stalling = new StallingStream(stream, 30_000, honorCancellation: true) };
        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var operation = Transfer.From(source).To(storage.OpenWrite("film.bin", WriteMode.Overwrite, null)).WithOptions(Options with { MaxConnections = 1 }).Build();
        var run = operation.RunAsync(cancellationToken: stopping.Token);
        await Eventually(() => stalling?.Stalled.IsCompleted == true);
        var running = operation.GetCheckpoint()!;
        stopping.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
        var stopped = operation.GetCheckpoint()!;

        // Stopping has it all flushed
        Assert.Equal((0, 30_000), (running.Completed, stopped.Completed));
        server.LosePower();
        var again = new MemorySource(content);
        await Transfer.From(again).To(storage.OpenWrite("film.bin", WriteMode.Overwrite, null)).WithOptions(Options).ResumeFrom(stopped).RunAsync(cancellationToken: Token);
        Assert.Equal(content, server.FileAt("film.bin"));
        Assert.Equal(30_000, again.Reads.Min(read => read.Range.Start));
    }

    [Fact]
    public async Task A_server_that_never_flushes_is_asked_once_and_one_that_stops_fails_the_transfer()
    {
        var server = new FakeSmbServer { Flushes = false };
        using var never = Share(server, TimeSpan.Zero);
        var content = Content(1, 60_000);

        await Transfer.From(new MemorySource(content)).To(never.OpenWrite("one.bin", WriteMode.Overwrite, null)).WithOptions(Options).RunAsync(cancellationToken: Token);
        await Transfer.From(new MemorySource(content)).To(never.OpenWrite("two.bin", WriteMode.Overwrite, null)).WithOptions(Options).RunAsync(cancellationToken: Token);
        Assert.Equal(1, server.FlushesAsked);

        // It could before, so something may be lost: a full disk behind it, or a broken one
        server.Flushes = true;
        using var stops = Share(server, TimeSpan.Zero);
        server.AfterWrite = _ => server.Flushes = false;
        var failed = await Assert.ThrowsAsync<TransferFailedException>(() => Transfer.From(new MemorySource(content)).To(stops.OpenWrite("three.bin", WriteMode.Overwrite, null))
            .WithOptions(Options with { Retry = new RetryPolicy { MaxRetries = 1, InitialDelay = TimeSpan.Zero, Jitter = false } }).RunAsync(cancellationToken: Token));
        Assert.Equal((TransferErrorKind.Network, TransferSide.Target), (failed.Error.Kind, failed.Side));
        Assert.Null(server.FileAt("three.bin"));
    }

    private static async Task Eventually(Func<bool> condition)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        while (!condition())
        {
            await Task.Delay(10, timeout.Token);
        }
    }

    #endregion
}
