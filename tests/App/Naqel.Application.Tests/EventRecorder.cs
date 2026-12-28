using Naqel.Contracts;

namespace Naqel.Application.Tests;

/// <summary>
/// Reads Naqel's events in the background from the moment it's made, so a test can wait for one.
/// </summary>
internal sealed class EventRecorder : IAsyncDisposable
{
    private readonly CancellationTokenSource _stop = new();
    private readonly Lock _lock = new();
    private readonly List<NaqelEvent> _events = [];
    private readonly Task _reading;

    public EventRecorder(INaqel naqel)
    {
        var subscription = naqel.SubscribeAsync(_stop.Token);
        _reading = Task.Run(async () =>
        {
            try
            {
                await foreach (var naqelEvent in subscription)
                {
                    lock (_lock)
                    {
                        _events.Add(naqelEvent);
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // Stopped
            }
        });
    }

    public IReadOnlyList<NaqelEvent> Events
    {
        get
        {
            lock (_lock)
            {
                return [.. _events];
            }
        }
    }

    public async Task<T> WaitForAsync<T>(Func<T, bool> match, string because) where T : NaqelEvent
    {
        T? found = null;
        await Eventually.Async(() => (found = Events.OfType<T>().FirstOrDefault(match)) != null, because);
        return found!;
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        await _reading;
        _stop.Dispose();
    }
}

internal static class Eventually
{
    public static Task Async(Func<bool> condition, string because) => Async(condition, () => because, TimeSpan.FromSeconds(10));

    public static async Task Async(Func<bool> condition, Func<string> because, TimeSpan limit)
    {
        var token = TestContext.Current.CancellationToken;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(limit);
        while (!condition())
        {
            try
            {
                await Task.Delay(5, timeout.Token);
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            {
                Assert.Fail($"Timed out waiting until {because()}");
            }
        }
    }
}
