using Naqel.Storage;

namespace Naqel.Core.Tests.Storage;

/// <summary>
/// One at a time has a name on a server.
/// </summary>
public sealed class PathLockTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("https://nas.test/dav/films/", "new/film.bin")]
    [InlineData("https://nas.test/dav/films", "new/film.bin")]
    [InlineData("https://nas.test/dav/", "films/new/film.bin")] // another location, on the folder above
    [InlineData("https://nas.test/dav/films/", "New/Film.bin")] // the same file, or not, as the server has it
    public async Task Who_wants_the_same_file_waits_until_its_free(string root, string path)
    {
        var first = await PathLock.AcquireAsync("https://nas.test/dav/films/", "new/film.bin", Token);
        using (await PathLock.AcquireAsync(root, "new/other.bin", Token))
        {
            // Another file waits for nothing
        }

        var second = PathLock.AcquireAsync(root, path, Token);
        await Task.Delay(50, Token);
        Assert.False(second.IsCompleted);

        first.Dispose();
        first.Dispose(); // once more does nothing
        using (await second)
        {
            var third = PathLock.AcquireAsync(root, path, Token);
            await Task.Delay(50, Token);
            Assert.False(third.IsCompleted);
            _ = third.ContinueWith(task => task.Result.Dispose(), Token, TaskContinuationOptions.None, TaskScheduler.Default);
        }
    }

    [Fact]
    public async Task Who_stops_waiting_leaves_it_to_the_next()
    {
        using var stop = new CancellationTokenSource();
        var first = await PathLock.AcquireAsync("smb:nas/media", "a.bin", Token);
        var second = PathLock.AcquireAsync("smb:nas/media", "a.bin", stop.Token);
        var third = PathLock.AcquireAsync("smb:nas/media", "a.bin", Token);

        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => second);
        Assert.False(third.IsCompleted);

        first.Dispose();
        (await third).Dispose();
    }
}
