using Naqel.Contracts;
using Naqel.Files;
using Naqel.Manager.Tests.Fakes;
using Naqel.Storage;

namespace Naqel.Application.Tests;

public sealed class LocationDetailsCacheTests
{
    private readonly ManualTime _time = new();
    private readonly LocationDetailsCache _spaces;
    private readonly FillingStorage _storage = new();

    public LocationDetailsCacheTests() => _spaces = new LocationDetailsCache(_time);

    private Task<LocationDetails> AskAsync(IStorage? storage = null) => _spaces.OfAsync(storage ?? _storage, TestContext.Current.CancellationToken);

    [Fact]
    public async Task A_storage_is_asked_every_five_minutes_at_most_and_what_it_said_last_is_kept()
    {
        var first = await AskAsync();
        _time.Advance(TimeSpan.FromMinutes(4.9));
        Assert.Equal((first, 1), (await AskAsync(), _storage.Asked));

        _time.Advance(TimeSpan.FromMinutes(0.1));

        Assert.NotEqual(first, await AskAsync());
        Assert.Equal(2, _storage.Asked);
    }

    [Fact]
    public async Task A_forgotten_storage_and_another_one_are_asked_at_once()
    {
        await AskAsync();
        _spaces.Forget(_storage);
        await AskAsync();
        var other = new FillingStorage();
        await AskAsync(other);

        Assert.Equal((2, 1), (_storage.Asked, other.Asked));
    }

    [Fact]
    public async Task A_storage_that_couldnt_say_is_asked_again_the_next_time()
    {
        _storage.Broken = true;
        await Assert.ThrowsAsync<IOException>(() => AskAsync());
        _storage.Broken = false;

        Assert.Equal(98, (await AskAsync()).Available);
    }

    [Fact]
    public async Task A_storage_that_doesnt_answer_is_given_up_waiting_for_but_not_asked_again_beside_that()
    {
        var answer = new TaskCompletionSource();
        _storage.Answers = answer.Task;
        for (var i = 0; i < 2; i++)
        {
            var asking = AskAsync();
            Assert.False(asking.IsCompleted);
            _time.Advance(LocationDetailsCache.AnswersWithin);
            Assert.Contains("10 seconds", (await Assert.ThrowsAsync<TimeoutException>(() => asking)).Message, StringComparison.Ordinal);
        }
        Assert.Equal(1, _storage.Asked);

        answer.SetResult();

        Assert.Equal((99, 1), ((await AskAsync()).Available, _storage.Asked));
    }

    // A storage that has less room each time it's asked
    private sealed class FillingStorage : IStorage, IStorageDetails
    {
        private readonly FileStorage _inner = new(Path.GetTempPath());

        public int Asked { get; private set; }

        public bool Broken { get; set; }

        public Task Answers { get; set; } = Task.CompletedTask;

        public StorageCapabilities Capabilities => _inner.Capabilities;

        public async Task<StorageDetails> GetDetailsAsync(CancellationToken cancellationToken)
        {
            Asked++;
            await Answers;
            return Broken ? throw new IOException("Off") : new StorageDetails { Available = 100 - Asked };
        }

        public Task<StorageItem?> GetAsync(string path, CancellationToken cancellationToken) => _inner.GetAsync(path, cancellationToken);

        public IAsyncEnumerable<StorageItem> ListAsync(string folder, bool recursive, CancellationToken cancellationToken) => _inner.ListAsync(folder, recursive, cancellationToken);

        public ITransferSource OpenRead(StorageItem file) => _inner.OpenRead(file);

        public ITransferTarget OpenWrite(string path, WriteMode mode, SourceInfo? info) => _inner.OpenWrite(path, mode, info);
    }
}
