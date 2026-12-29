using Microsoft.Extensions.Logging.Abstractions;
using Naqel.Application;

namespace Naqel.Server.Tests;

/// <summary>
/// Naqel starting and stopping with the server.
/// </summary>
public sealed class NaqelHostTests : IDisposable
{
    private readonly string _temp = Directory.CreateTempSubdirectory("NaqelHostTests").FullName;

    public void Dispose() => Directory.Delete(_temp, recursive: true);

    [Fact]
    public async Task Whoever_stops_it_while_its_stopping_waits_until_it_has()
    {
        // Something of Naqel's that ends only when the test lets it
        var ends = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stopping = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var options = new NaqelAppOptions { DataDirectory = Path.Combine(_temp, "data"), DefaultPluginSources = [] };
        options.BuiltIns.Add(new BuiltInPlugin("test.slow", registry => registry.AddBackgroundWork(async token =>
        {
            await using var told = token.Register(() => stopping.TrySetResult());
            await ends.Task;
        })));
        var host = new NaqelHost(options, NullLogger<NaqelHost>.Instance, NullLoggerFactory.Instance);
        await host.StartAsync(TestContext.Current.CancellationToken);

        var first = host.StopAsync(CancellationToken.None);
        await stopping.Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        var second = host.StopAsync(CancellationToken.None);

        Assert.False(first.IsCompleted);
        Assert.False(second.IsCompleted);
        ends.SetResult();
        await Task.WhenAll(first, second).WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
    }
}
