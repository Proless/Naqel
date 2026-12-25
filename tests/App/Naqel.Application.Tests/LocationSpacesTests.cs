using Naqel.Contracts;
using Naqel.Files;
using Naqel.Manager.Tests.Fakes;
using Naqel.Storage;

namespace Naqel.Application.Tests;

public sealed class LocationSpacesTests
{
    private readonly ManualTime _time = new();
    private readonly LocationSpaces _spaces;
    private readonly FillingStorage _storage = new();

    public LocationSpacesTests() => _spaces = new LocationSpaces(_time);

    private Task<LocationSpace> AskAsync(IStorage? storage = null) => _spaces.OfAsync(storage ?? _storage, TestContext.Current.CancellationToken);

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

    // A storage that has less room each time it's asked
    private sealed class FillingStorage : IStorage, IStorageSpace
    {
        private readonly FileStorage _inner = new(Path.GetTempPath());

        public int Asked { get; private set; }

        public bool Broken { get; set; }

        public StorageCapabilities Capabilities => _inner.Capabilities;

        public Task<StorageSpace?> GetSpaceAsync(CancellationToken cancellationToken)
        {
            Asked++;
            return Broken ? throw new IOException("Off") : Task.FromResult<StorageSpace?>(new StorageSpace(100 - Asked));
        }

        public Task<StorageItem?> GetAsync(string path, CancellationToken cancellationToken) => _inner.GetAsync(path, cancellationToken);

        public IAsyncEnumerable<StorageItem> ListAsync(string folder, bool recursive, CancellationToken cancellationToken) => _inner.ListAsync(folder, recursive, cancellationToken);

        public ITransferSource OpenRead(StorageItem file) => _inner.OpenRead(file);

        public ITransferTarget OpenWrite(string path, WriteMode mode, SourceInfo? info) => _inner.OpenWrite(path, mode, info);
    }
}
