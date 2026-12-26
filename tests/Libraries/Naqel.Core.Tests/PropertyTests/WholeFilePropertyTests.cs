extern alias smb;

using CsCheck;
using Naqel.Core.Tests.Fakes;
using Naqel.Storage;
using smb::Naqel.Smb;

namespace Naqel.Core.Tests.PropertyTests;

/// <summary>
/// Transfers that write the same few files of a storage at once, taking turns step by step in a generated order: written
/// in pieces, broken off, paused and continued, given up, with connections that break and answers that get lost. Whatever
/// the order, a file under a name of its own is exactly one of the contents, and none that completed is missing. A failure
/// prints the shortest order CsCheck could find and a seed to replay it with.
/// </summary>
public sealed class WholeFilePropertyTests
{
    private const int Transfers = 5;

    // Only the first two are common, so that transfers get far enough to meet
    private enum Step
    {
        Write,
        Complete,
        BreakOff,
        PauseAndContinue,
        GiveUp,
        BreakConnections,
        LoseRenameAnswer
    }

    private sealed record Scenario(StorageKind Kind, WriteMode Mode, int[] Lengths, bool[] SecondFile, (int Transfer, Step Step)[] Order);

    private static readonly Gen<Scenario> ScenarioGen =
        from kind in Gen.Enum<StorageKind>()
        from mode in Gen.Enum<WriteMode>()
        from lengths in Gen.Int[1, 4_000].Array[Transfers]
        from secondFile in Gen.Bool.Array[Transfers]
        from order in Gen.Select(Gen.Int[0, Transfers - 1], Gen.Frequency(
            (6, Gen.Const(Step.Write)), (3, Gen.Const(Step.Complete)), (1, Gen.Const(Step.BreakOff)), (1, Gen.Const(Step.PauseAndContinue)),
            (1, Gen.Const(Step.GiveUp)), (1, Gen.Const(Step.BreakConnections)), (1, Gen.Const(Step.LoseRenameAnswer)))).Array[0, 60]
        select new Scenario(kind, mode, lengths, secondFile, order);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public Task Transfers_of_the_same_files_at_once_leave_each_whole_and_none_missing()
    {
        return ScenarioGen.SampleAsync(RunAsync, iter: StorageUnderTest.OnServers ? 100 : 400, threads: 1, print: Describe, writeLine: TestContext.Current.TestOutputHelper!.WriteLine);
    }

    private static async Task RunAsync(Scenario scenario)
    {
        using var storage = new StorageUnderTest(scenario.Kind);
        var writers = new List<Writer>();
        for (var i = 0; i < Transfers; i++)
        {
            writers.Add(new Writer(storage.Storage, scenario.SecondFile[i] ? "b.bin" : "a.bin", scenario.Mode, Content(i, scenario.Lengths[i])));
        }

        foreach (var (transfer, step) in scenario.Order.Concat(Enumerable.Range(0, Transfers).Select(i => (i, Step.Complete))))
        {
            var writer = writers[transfer];
            switch (step)
            {
                case Step.BreakConnections:
                    storage.BreakConnections();
                    break;
                case Step.LoseRenameAnswer:
                    storage.LoseRenameAnswer();
                    break;
                default:
                    await writer.TakeAsync(step);
                    break;
            }
        }

        // What each completed one says it wrote
        var files = storage.Files();
        Assert.DoesNotContain(files.Keys, StorageFileNames.IsPartial);
        foreach (var byPath in writers.GroupBy(writer => writer.Path))
        {
            var completed = byPath.Where(writer => writer.CompletedAs != null).OrderBy(writer => writer.Order).ToList();
            var wanting = byPath.Where(writer => !writer.GivenUp).ToList();
            switch (scenario.Mode)
            {
                case WriteMode.KeepBoth:
                    // Each beside the others, under a name only it has
                    Assert.Equal(wanting.Count, completed.Count);
                    Assert.Equal(completed.Count, completed.Select(writer => writer.CompletedAs).Distinct().Count());
                    Assert.All(completed, writer => Assert.Equal(writer.Content, files[writer.CompletedAs!]));
                    break;
                case WriteMode.Overwrite:
                    Assert.Equal(wanting.Count, completed.Count);
                    Assert.Equal(completed.LastOrDefault()?.Content, files.TryGetValue(byPath.Key, out var last) ? last : null);
                    break;
                default:
                    // The first one's stays, and the others say that it was there
                    Assert.Equal(Math.Min(1, wanting.Count), completed.Count);
                    Assert.Equal(completed.SingleOrDefault()?.Content, files.TryGetValue(byPath.Key, out var only) ? only : null);
                    Assert.All(wanting.Where(writer => writer.CompletedAs == null), writer => Assert.Equal(TransferErrorKind.AlreadyExists, writer.Refused));
                    break;
            }
        }
        Assert.All(files.Values, content => Assert.Contains(writers, writer => writer.Content.SequenceEqual(content)));
    }

    private sealed record PowerScenario(int Length, int Connections, bool FlushesOften, int[] LosesPowerAt, int StopsAt, bool ContinuesFromRunning);

    private static readonly Gen<PowerScenario> PowerGen =
        from length in Gen.Int[0, 30_000]
        from connections in Gen.Int[1, 4]
        from flushesOften in Gen.Bool
        from losesPowerAt in Gen.Int[1, 40].Array[0, 4]
        from stopsAt in Gen.Int[1, 60]
        from continuesFromRunning in Gen.Bool
        select new PowerScenario(length, connections, flushesOften, losesPowerAt, stopsAt, continuesFromRunning);

    /// <summary>
    /// The server loses its power, with everything it hadn't flushed, whenever; and Naqel stops once on the way, and goes on
    /// from the last checkpoint it had, or as after a crash, from one taken while the file was written.
    /// </summary>
    [Fact]
    public Task A_server_that_loses_power_at_any_moment_never_costs_a_completed_file_anything()
    {
        return PowerGen.SampleAsync(LosePowerAsync, iter: 300, threads: 1, print: scenario => $"{scenario} at [{string.Join(" ", scenario.LosesPowerAt)}]", writeLine: TestContext.Current.TestOutputHelper!.WriteLine);
    }

    private static async Task LosePowerAsync(PowerScenario scenario)
    {
        var content = Content(1, scenario.Length);
        var server = new FakeSmbServer();
        using var storage = new SmbStorage(new SmbOptions("nas.local", "media", "me", "secret"), server.ConnectAsync) { FlushInterval = scenario.FlushesOften ? TimeSpan.Zero : TimeSpan.FromHours(1) };
        var options = new TransferOptions { MaxConnections = scenario.Connections, MinSplitPartSize = 2_000, BufferSize = 700, Retry = new RetryPolicy { MaxRetries = 10, InitialDelay = TimeSpan.Zero, Jitter = false } };
        var operation = Transfer.From(new MemorySource(content)).To(storage.OpenWrite("film.bin", WriteMode.KeepBoth, null)).WithOptions(options).Build();
        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(Token);
        TransferCheckpoint? running = null;
        server.AfterWrite = writes =>
        {
            if (writes == scenario.StopsAt)
            {
                running = operation.GetCheckpoint();
                stopping.Cancel();
            }
            if (scenario.LosesPowerAt.Contains(writes))
            {
                server.LosePower();
            }
        };

        try
        {
            await operation.RunAsync(cancellationToken: stopping.Token);
        }
        catch (OperationCanceledException)
        {
            server.LosePower();
            var checkpoint = scenario.ContinuesFromRunning ? running : operation.GetCheckpoint();
            var again = Transfer.From(new MemorySource(content)).To(storage.OpenWrite("film.bin", WriteMode.KeepBoth, null)).WithOptions(options);
            await (checkpoint == null ? again : again.ResumeFrom(checkpoint)).RunAsync(cancellationToken: Token);
        }

        server.LosePower();
        Assert.Equal(content, server.FileAt("film.bin"));
    }

    // Different at every place, so a mixed file is none of them
    private static byte[] Content(int transfer, int length) => [.. Enumerable.Range(0, length).Select(i => (byte)(i * 7 + transfer * 41 + 1))];

    private static string Describe(Scenario scenario) =>
        $"{scenario.Kind} {scenario.Mode} [{string.Join(" ", scenario.Lengths)}] second: [{string.Join(" ", scenario.SecondFile)}] {string.Join(", ", scenario.Order.Select(step => $"{step.Transfer} {step.Step}"))}";

    /// <summary>One transfer, a step at a time, as the engine takes them with a session.</summary>
    private sealed class Writer(IStorage storage, string path, WriteMode mode, byte[] content)
    {
        private static int _completions;

        private readonly SourceInfo _source = new() { Length = content.Length };
        private readonly ITransferTarget _target = storage.OpenWrite(path, mode, null);
        private ITargetSession? _session;
        private int _written;

        public string Path => path;

        public byte[] Content => content;

        public string? CompletedAs { get; private set; }

        public int Order { get; private set; }

        public TransferErrorKind? Refused { get; private set; }

        public bool GivenUp { get; private set; }

        public async Task TakeAsync(Step step)
        {
            if (CompletedAs != null || GivenUp || Refused != null)
            {
                return;
            }
            try
            {
                _session ??= await AgainAsync(() => _target.OpenAsync(new TargetOpenRequest(_source), Token));
                switch (step)
                {
                    case Step.Write:
                        await WriteAsync(Math.Min(700, content.Length - _written));
                        break;
                    case Step.BreakOff:
                        await BreakOffAsync();
                        break;
                    case Step.PauseAndContinue when _session.ResumeToken is { } token:
                        await _session.DisposeAsync();
                        _session = await AgainAsync(() => _target.OpenAsync(new TargetOpenRequest(_source, token), Token));
                        break;
                    case Step.GiveUp:
                        await AgainAsync(AbortAsync);
                        GivenUp = true;
                        break;
                    case Step.Complete:
                        await WriteAsync(content.Length - _written);
                        await AgainAsync(async () =>
                        {
                            await _session.CompleteAsync(Token);
                            return true;
                        });
                        CompletedAs = _session.Metadata[StorageMetadata.Path];
                        Order = Interlocked.Increment(ref _completions);
                        await _session.DisposeAsync();
                        break;
                }
            }
            catch (TransferException ex) when (ex.Kind == TransferErrorKind.AlreadyExists)
            {
                Refused = ex.Kind;
                if (_session != null)
                {
                    await AgainAsync(AbortAsync);
                }
            }
        }

        // Only a storage that keeps parts can take the content in pieces, the others get it whole, from the start
        private async Task WriteAsync(int count)
        {
            var (from, length) = _target.Capabilities.ResumableParts ? (_written, count) : (0, content.Length);
            if (from + length == _written)
            {
                return;
            }
            await AgainAsync(async () =>
            {
                await _session!.WritePartAsync(Range(from, length), new MemoryStream(content, from, length), Token);
                return true;
            });
            _written = from + length;
        }

        // Writes some of what's left, which a later write writes again
        private async Task BreakOffAsync()
        {
            var from = _target.Capabilities.ResumableParts ? _written : 0;
            var part = new MemoryStream(content, from, content.Length - from);
            var after = Math.Min(100, part.Length / 2);
            await Assert.ThrowsAnyAsync<Exception>(() => _session!.WritePartAsync(Range(from, part.Length), new FailingStream(part, after, () => new IOException("Broken off")), Token));
        }

        private ByteRange Range(long from, long length) => _target.Capabilities.ResumableParts ? new ByteRange(from, length) : ByteRange.All;

        private async Task<bool> AbortAsync()
        {
            await _session!.AbortAsync(Token);
            await _session.DisposeAsync();
            return true;
        }

        // Once more on another connection, as the engine does after one that broke
        private static async Task<T> AgainAsync<T>(Func<Task<T>> request)
        {
            while (true)
            {
                try
                {
                    return await request();
                }
                catch (TransferException ex) when (ex.IsTransient)
                {
                }
            }
        }
    }
}
