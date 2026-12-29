using Naqel.Data;

namespace Naqel.Application.Tests;

/// <summary>
/// That Naqel's data folder is its user's alone on Linux, however it came to be, and that nothing else is closed to anyone.
/// </summary>
public sealed class DataFolderTests : IDisposable
{
    private const UnixFileMode Private = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
    private const UnixFileMode Group = UnixFileMode.GroupRead | UnixFileMode.GroupExecute;
    private const UnixFileMode Open = Private | Group | UnixFileMode.OtherRead | UnixFileMode.OtherExecute;

    private readonly string _temp = Path.Combine(Path.GetTempPath(), "NaqelDataFolderTests", Guid.NewGuid().ToString("N"));

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        if (Directory.Exists(_temp))
        {
            Directory.Delete(_temp, recursive: true);
        }
    }

    private string Folder(string name)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows' folders are as private as the one they're in");
        return Path.Combine(_temp, name);
    }

#pragma warning disable CA1416 // Skipped on Windows
    private static UnixFileMode ModeOf(string folder) => File.GetUnixFileMode(folder);

    [Fact]
    public async Task Naqel_makes_its_data_folder_for_its_user_alone()
    {
        var folder = Folder("new");

        await (await NaqelApp.StartAsync(new NaqelAppOptions { DataDirectory = folder, DefaultPluginSources = [] }, Token)).DisposeAsync();

        Assert.Equal(Private, ModeOf(folder));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("naqel.db")]
    public void One_thats_there_is_closed_to_other_users_but_not_to_its_group(string? file)
    {
        var folder = Folder("there");
        Directory.CreateDirectory(folder);
        if (file != null)
        {
            File.WriteAllText(Path.Combine(folder, file), "");
        }
        File.SetUnixFileMode(folder, Open);

        DataFolder.Create(folder);

        Assert.Equal(Private | Group, ModeOf(folder));
    }

    [Fact]
    public void A_folder_with_something_elses_files_stays_as_it_is()
    {
        var folder = Folder("shared");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "photo.jpg"), "");
        File.SetUnixFileMode(folder, Open);

        DataFolder.Create(folder);

        Assert.Equal(Open, ModeOf(folder));
    }
#pragma warning restore CA1416
}
