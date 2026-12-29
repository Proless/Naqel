using System.Security.Cryptography;
using Naqel.Core.Tests.Fakes;
using Naqel.Files;
using Naqel.Streams;

namespace Naqel.Core.Tests.Transfers;

/// <summary>
/// Reading back what was written and comparing it with what was transferred, before the target makes it visible
/// (<see cref="TransferOptions.ReadBack"/>).
/// </summary>
public sealed class ReadBackTests : IDisposable
{
    private const int Block = 1_000;

    private static readonly TransferOptions Options = new()
    {
        Retry = new RetryPolicy { MaxRetries = 3, InitialDelay = TimeSpan.Zero, Jitter = false },
        MinSplitPartSize = 500,
        BufferSize = 300,
        ReadBack = true,
        ReadBackBlockSize = Block
    };

    // As a file, which takes any range again
    private static readonly TargetCapabilities AnyRange = new() { ParallelParts = true, SplittableParts = true, ResumableParts = true, Resumable = true, Verifiable = true };

    // As an upload to a server that takes a file only whole
    private static readonly TargetCapabilities WholeOnly = new() { Verifiable = true };

    private readonly TempDirectory _temp = new();
    private readonly byte[] _content = Content(10_500);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => _temp.Dispose();

    private static byte[] Content(int length)
    {
        var content = new byte[length];
        new Random(23).NextBytes(content);
        return content;
    }

    private static Task<TransferResult> RunAsync(ITransferSource source, ITransferTarget target, TransferOptions options, IProgress<TransferProgress>? progress = null) =>
        new TransferClient(options).From(source).To(target).RunAsync(progress, Token);

    // Spoils a byte each time it's written, for the first so many times
    private static Action<int, long, Memory<byte>> Spoil(long at, int times = 1) => (_, position, bytes) =>
    {
        if (at >= position && at < position + bytes.Length && Interlocked.Decrement(ref times) >= 0)
        {
            bytes.Span[(int)(at - position)] ^= 0x40;
        }
    };

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    public async Task What_the_target_has_is_compared_with_what_passed_before_its_visible(int connections)
    {
        var target = new MemoryTarget { Capabilities = AnyRange };

        var result = await RunAsync(new MemorySource(_content), target, Options with { MaxConnections = connections });

        Assert.True(result.ReadBack);
        Assert.True(target.Session.Completed);
        Assert.Equal(_content, target.Session.Data);
        // Every byte once, each connection what follows in one read
        Assert.Equal(connections, target.Session.ReadBacks.Count);
        Assert.Equal(_content.Length, target.Session.ReadBacks.Sum(range => range.Length));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    public async Task Only_what_differs_is_transferred_again(int connections)
    {
        var source = new MemorySource(_content);
        var target = new MemoryTarget { Capabilities = AnyRange, OnStore = Spoil(at: 5_300) };

        var result = await RunAsync(source, target, Options with { MaxConnections = connections, AdaptiveSplitting = false });

        Assert.True(result.ReadBack);
        Assert.Equal(_content, target.Session.Data);
        Assert.Equal(_content.Length, result.Transferred);
        var again = target.Session.Writes[^1];
        Assert.InRange(5_300, again.Start, again.End!.Value);
        Assert.InRange(again.Length!.Value, 1, Block);
        // And only that is read back again
        Assert.Equal(again, target.Session.ReadBacks[^1]);
        Assert.Equal(_content.Length + again.Length, target.Session.ReadBacks.Sum(range => range.Length));
    }

    [Fact]
    public async Task A_target_that_takes_a_file_only_whole_gets_all_of_it_again()
    {
        var target = new MemoryTarget { Capabilities = WholeOnly, OnStore = Spoil(at: 5_300) };

        var result = await RunAsync(new MemorySource(_content), target, Options);

        Assert.True(result.ReadBack);
        Assert.Equal([true, false], target.Sessions.Select(session => session.Aborted));
        Assert.Equal(_content, target.Sessions[1].Data);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task What_still_differs_fails_and_leaves_nothing(bool anyRange)
    {
        var target = new MemoryTarget { Capabilities = anyRange ? AnyRange : WholeOnly, OnStore = Spoil(at: 5_300, times: int.MaxValue) };

        var why = await Assert.ThrowsAsync<TransferFailedException>(() => RunAsync(new MemorySource(_content), target, Options));

        Assert.Equal((TransferErrorKind.Integrity, TransferSide.Target, false), (why.Kind, why.Side, why.IsTransient));
        Assert.All(target.Sessions, session => Assert.Equal((false, true), (session.Completed, session.Aborted)));
    }

    [Fact]
    public async Task What_the_target_lost_differs_too()
    {
        // A server that restarted since has only the start of the file
        var restarted = false;
        var target = new MemoryTarget
        {
            Capabilities = WholeOnly,
            OnReadBack = (_, content) =>
            {
                (var first, restarted) = (!restarted, true);
                return Task.FromResult(first ? new MemoryStream(_content, 0, 4_000) : content);
            }
        };

        await RunAsync(new MemorySource(_content), target, Options);

        Assert.Equal([true, false], target.Sessions.Select(session => session.Aborted));
    }

    [Fact]
    public async Task Without_being_asked_nothing_is_read_back()
    {
        var target = new MemoryTarget { Capabilities = AnyRange, OnStore = Spoil(at: 5_300) };

        var result = await RunAsync(new MemorySource(_content), target, Options with { ReadBack = false });

        Assert.False(result.ReadBack);
        Assert.Empty(target.Session.ReadBacks);
        Assert.NotEqual(_content, target.Session.Data);
    }

    [Fact]
    public async Task A_target_that_cant_be_read_back_says_so()
    {
        var result = await RunAsync(new MemorySource(_content), new MemoryTarget { Capabilities = AnyRange with { Verifiable = false } }, Options);

        Assert.False(result.ReadBack);
    }

    [Fact]
    public async Task What_was_written_before_an_interruption_is_compared_too()
    {
        var target = new MemoryTarget { Capabilities = AnyRange, OnStore = Spoil(at: 1_200) };
        var broken = new MemorySource(_content) { WrapContent = (_, _, stream) => new FailingStream(stream, 6_300, () => new UnauthorizedAccessException("Signed out")) };
        var first = new TransferClient(Options).From(broken).To(target).Build();
        await Assert.ThrowsAsync<TransferFailedException>(() => first.RunAsync(cancellationToken: Token));
        // As it's kept until later
        var checkpoint = TransferCheckpoint.Deserialize(first.GetCheckpoint()!.Serialize());
        Assert.Equal(6_300, checkpoint.Completed);
        var source = new MemorySource(_content);

        var result = await new TransferClient(Options).From(source).To(target).ResumeFrom(checkpoint).RunAsync(cancellationToken: Token);

        Assert.True(result.ReadBack);
        Assert.Equal(_content, target.Sessions[1].Data);
        Assert.Equal([new ByteRange(6_300, 4_200), new ByteRange(1_000, 1_000)], source.Reads.Select(read => read.Range));
    }

    [Fact]
    public async Task What_a_checkpoint_has_no_hash_of_is_transferred_again()
    {
        var target = new MemoryTarget { Capabilities = AnyRange };
        var broken = new MemorySource(_content) { WrapContent = (_, _, stream) => new FailingStream(stream, 6_300, () => new UnauthorizedAccessException("Signed out")) };
        var first = new TransferClient(Options).From(broken).To(target).Build();
        await Assert.ThrowsAsync<TransferFailedException>(() => first.RunAsync(cancellationToken: Token));
        var kept = first.GetCheckpoint()!;
        var fewer = new TransferCheckpoint(kept.Length, kept.SourceIdentity, kept.SourceVersion, kept.ResumeToken, kept.Parts, kept.Hashes!.Take(3));
        var source = new MemorySource(_content);

        var result = await new TransferClient(Options).From(source).To(target).ResumeFrom(fewer).RunAsync(cancellationToken: Token);

        Assert.Equal((true, 3_000), (result.ReadBack, result.Resumed));
        Assert.Equal(3_000, Assert.Single(source.Reads).Range.Start);
    }

    [Fact]
    public async Task A_transfer_that_began_without_goes_on_without_and_says_so()
    {
        var target = new MemoryTarget { Capabilities = AnyRange };
        var broken = new MemorySource(_content) { WrapContent = (_, _, stream) => new FailingStream(stream, 6_300, () => new UnauthorizedAccessException("Signed out")) };
        var first = new TransferClient(Options with { ReadBack = false }).From(broken).To(target).Build();
        await Assert.ThrowsAsync<TransferFailedException>(() => first.RunAsync(cancellationToken: Token));
        Assert.Null(first.GetCheckpoint()!.Hashes);

        var result = await new TransferClient(Options).From(new MemorySource(_content)).To(target).ResumeFrom(first.GetCheckpoint()!).RunAsync(cancellationToken: Token);

        Assert.Equal((false, 6_300), (result.ReadBack, result.Resumed));
        Assert.Equal(_content, target.Sessions[1].Data);
    }

    [Fact]
    public async Task A_read_that_breaks_goes_on_where_it_was()
    {
        var target = new MemoryTarget
        {
            Capabilities = AnyRange,
            OnReadBack = (read, content) => Task.FromResult(read == 0 ? new FailingStream(content, 4_321, () => new IOException("The connection was reset")) : content)
        };

        var result = await RunAsync(new MemorySource(_content), target, Options);

        Assert.True(result.ReadBack);
        Assert.Equal([new ByteRange(0, 10_500), new ByteRange(4_321, 10_500 - 4_321)], target.Session.ReadBacks);
        Assert.Single(target.Session.Writes);
    }

    [Fact]
    public async Task A_target_that_cant_be_read_for_good_fails_without_losing_what_it_has()
    {
        var target = new MemoryTarget
        {
            Capabilities = AnyRange,
            // As a storage's own source says it, which isn't the transfer's
            OnReadBack = (_, _) => throw new TransferException("There's no such file", TransferErrorKind.NotFound, side: TransferSide.Source)
        };
        var operation = new TransferClient(Options).From(new MemorySource(_content)).To(target).Build();

        var why = await Assert.ThrowsAsync<TransferFailedException>(() => operation.RunAsync(cancellationToken: Token));

        Assert.Equal((TransferErrorKind.NotFound, TransferSide.Target), (why.Kind, why.Side));
        Assert.Equal((false, false), (target.Session.Completed, target.Session.Aborted));
        Assert.Equal(_content.Length, operation.GetCheckpoint()!.Completed);
    }

    [Fact]
    public async Task A_read_that_stalls_is_given_up_and_tried_again()
    {
        var target = new MemoryTarget
        {
            Capabilities = AnyRange,
            OnReadBack = (read, content) => Task.FromResult<Stream>(read == 0 ? new StallingStream(content, 2_000, honorCancellation: false) : content)
        };

        var result = await RunAsync(new MemorySource(_content), target, Options with { ResponseTimeout = TimeSpan.FromMilliseconds(100) });

        Assert.True(result.ReadBack);
        Assert.True(target.Session.ReadBacks.Count > 1);
    }

    [Fact]
    public async Task Progress_says_how_much_was_checked()
    {
        var reports = new List<TransferProgress>();
        var gate = new TaskCompletionSource<bool>();
        var progress = new Handler(report =>
        {
            reports.Add(report);
            if (report is { State: TransferState.Verifying, Verified: > 0 })
            {
                gate.TrySetResult(true);
            }
        });
        var target = new MemoryTarget { Capabilities = AnyRange, OnReadBack = (_, content) => Task.FromResult<Stream>(new GatedStream(content, 5_000, gate.Task)) };

        await RunAsync(new MemorySource(_content), target, Options with { ProgressInterval = TimeSpan.FromMilliseconds(5) }, progress);

        var checking = reports.Last(report => report.State == TransferState.Verifying);
        Assert.InRange(checking.Verified, 1, _content.Length);
        Assert.Equal(_content.Length, checking.Transferred);
        Assert.Equal((TransferState.Completed, _content.Length), (reports[^1].State, reports[^1].Verified));
    }

    [Fact]
    public async Task A_required_checksum_is_still_that_of_what_passed()
    {
        var target = new MemoryTarget { Capabilities = AnyRange, OnStore = Spoil(at: 700) };
        var checksum = new Checksum(HashAlgorithmName.SHA256, SHA256.HashData(_content));

        var result = await RunAsync(new MemorySource(_content), target, Options with { ExpectedChecksum = checksum });

        Assert.Equal((checksum, true), (result.VerifiedChecksum, result.ReadBack));
        Assert.Equal(_content, target.Session.Data);
    }

    [Fact]
    public async Task Files_and_streams_are_read_back()
    {
        var path = _temp.File("content.bin");
        using var stream = new MemoryStream();
        stream.Write([1, 2, 3], 0, 3);

        var file = await RunAsync(new MemorySource(_content), FileTarget.At(path), Options with { MaxConnections = 3 });
        var written = await RunAsync(new MemorySource(_content), StreamTarget.To(stream), Options with { MaxConnections = 3 });

        Assert.Equal((true, true), (file.ReadBack, written.ReadBack));
        Assert.Equal(_content, File.ReadAllBytes(path));
        Assert.Equal([1, 2, 3, .. _content], stream.ToArray());
    }

    [Fact]
    public async Task A_file_that_was_spoiled_on_its_disk_is_repaired()
    {
        var path = _temp.File("content.bin");
        // Someone else writes into the partial file while the last bytes arrive
        var arrived = 0;
        var source = new MemorySource(_content)
        {
            WrapContent = (read, _, stream) => read > 0 ? stream : new ObservedStream(stream, count =>
            {
                if (count > 0 && (arrived += count) == _content.Length)
                {
                    using var partial = new FileStream(Assert.Single(Directory.GetFiles(_temp.Path)), FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
                    partial.Seek(3_210, SeekOrigin.Begin);
                    partial.WriteByte((byte)~_content[3_210]);
                }
            })
        };

        var result = await RunAsync(source, FileTarget.At(path), Options);

        Assert.True(result.ReadBack);
        Assert.Equal(new ByteRange(3_000, 1_000), source.Reads[^1].Range);
        Assert.Equal(_content, File.ReadAllBytes(path));
    }

    [Fact]
    public void Large_content_has_larger_blocks()
    {
        const long blockSize = 8 * 1024 * 1024;
        static long FirstOf(long length)
        {
            var hashes = new Naqel.Engine.BlockHashes(length, blockSize);
            using (var run = hashes.StartAt(0))
            {
                var piece = new byte[1024 * 1024];
                for (var i = 0; i < 40; i++)
                {
                    run.Append(piece);
                }
            }
            return hashes.All[0].Range.Length!.Value;
        }

        Assert.Equal(blockSize, FirstOf(1));
        Assert.Equal(blockSize, FirstOf(4096 * blockSize));
        Assert.Equal(2 * blockSize, FirstOf(4096 * blockSize + 1));
        Assert.Equal(4 * blockSize, FirstOf(4 * 4096 * blockSize));
    }

    // Hands progress on at once
    private sealed class Handler(Action<TransferProgress> handle) : IProgress<TransferProgress>
    {
        public void Report(TransferProgress value) => handle(value);
    }
}
