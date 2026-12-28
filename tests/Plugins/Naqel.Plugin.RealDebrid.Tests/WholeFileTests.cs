namespace Naqel.Plugin.RealDebrid.Tests;

/// <summary>Replacing a file while something is in the way of it.</summary>
public sealed class WholeFileTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), "NaqelWholeFileTests", Guid.NewGuid().ToString("N"), "file.txt");

    public WholeFileTests() => Directory.CreateDirectory(Path.GetDirectoryName(_path)!);

    public void Dispose() => Directory.Delete(Path.GetDirectoryName(_path)!, recursive: true);

    [Fact]
    public async Task A_file_that_cant_be_replaced_for_a_moment_is_replaced_after_it()
    {
        // A folder of its name is in the way on every system, as a program that has it open is only on Windows
        Directory.CreateDirectory(_path);

        var replacing = Task.Run(() => WholeFile.Replace(_path, "new"), TestContext.Current.CancellationToken);
        await Task.Delay(100, TestContext.Current.CancellationToken);
        Directory.Delete(_path);
        await replacing;

        Assert.Equal("new", await File.ReadAllTextAsync(_path, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void One_that_stays_so_says_why()
    {
        Directory.CreateDirectory(_path);

        var failure = Record.Exception(() => WholeFile.Replace(_path, "new"));

        Assert.True(failure is IOException or UnauthorizedAccessException, $"{failure}");
    }
}
