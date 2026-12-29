using Naqel.Manager;

namespace Naqel.Application.Tests;

public sealed class AppWorkFolderTests : IDisposable
{
    private readonly string _temp = Directory.CreateTempSubdirectory("naqel-work-folder-").FullName;

    [Fact]
    public async Task Once_its_disposed_of_nothing_it_was_trying_is_in_the_folder_anymore()
    {
        // Several times, as each has only a moment in which the file is there
        for (var i = 0; i < 20; i++)
        {
            var disk = Directory.CreateDirectory(Path.Combine(_temp, $"disk{i}")).FullName;
            var data = Path.Combine(_temp, "data");
            var store = new MemorySettingsStore();
            var options = new NaqelAppOptions { DataDirectory = data, WorkFolder = disk };
            var folder = new AppWorkFolder(options, data, new AppSettingsStore(store, []), new FolderMounts(store, "mounts", data, TimeProvider.System, _ => { }));
            await folder.LoadAsync(TestContext.Current.CancellationToken);
            using var stopping = new CancellationTokenSource();

            var trying = folder.TestAsync(disk, stopping.Token);
            var written = SpinWait.SpinUntil(() => trying.IsCompleted || Tried(disk).Length > 0, TimeSpan.FromSeconds(30));
            await stopping.CancelAsync();
            await folder.DisposeAsync();

            Assert.True(written, "nothing was tried in the folder");
            Assert.Empty(Tried(disk));
            // Whether it was done before it was canceled doesn't matter here
            await trying.ContinueWith(_ => { }, TestContext.Current.CancellationToken, TaskContinuationOptions.None, TaskScheduler.Default);
        }
    }

    public void Dispose() => Directory.Delete(_temp, recursive: true);

    private static string[] Tried(string disk) => Directory.GetFiles(disk, "test-*", SearchOption.AllDirectories);
}
