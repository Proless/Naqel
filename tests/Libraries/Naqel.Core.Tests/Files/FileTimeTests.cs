using Naqel.Core.Tests.Fakes;
using Naqel.Files;

namespace Naqel.Core.Tests.Files;

/// <summary>
/// When a file written on this computer says it was last changed.
/// </summary>
public sealed class FileTimeTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"naqel-time-{Guid.NewGuid():N}.txt");

    public void Dispose() => File.Delete(_path);

    [Theory]
    [InlineData("2024-03-01T12:00:00Z", true)]
    // What servers without a clock say, which is no file's time
    [InlineData("1970-01-01T00:00:00Z", false)]
    [InlineData("0001-01-01T00:00:00Z", false)]
    public async Task A_file_gets_its_sources_time_where_it_is_one(string time, bool kept)
    {
        var modified = DateTimeOffset.Parse(time, System.Globalization.CultureInfo.InvariantCulture);

        await Transfer.From(new StampedSource(new MemorySource([1, 2, 3]), modified)).To(FileTarget.At(_path)).RunAsync(cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(3, new FileInfo(_path).Length);
        Assert.Equal(kept, File.GetLastWriteTimeUtc(_path) == modified.UtcDateTime);
    }
}
