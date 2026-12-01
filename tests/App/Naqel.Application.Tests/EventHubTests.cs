using Naqel.Contracts;

namespace Naqel.Application.Tests;

/// <summary>
/// Handing events to subscribers: each gets every event from when it subscribed, and one that falls behind hears so.
/// </summary>
public sealed class EventHubTests
{
    private static NaqelEvent At(int second) => new LocationsChanged { Time = DateTimeOffset.UnixEpoch.AddSeconds(second) };

    [Fact(Timeout = 10_000)]
    public async Task Each_subscriber_gets_every_event_from_when_it_subscribed()
    {
        var token = TestContext.Current.CancellationToken;
        var hub = new EventHub(capacity: 10);
        hub.Publish(At(0));
        var first = hub.Subscribe(token);
        hub.Publish(At(1));
        var second = hub.Subscribe(token);
        hub.Publish(At(2));
        hub.Complete();

        Assert.Equal([1, 2], await SecondsAsync(first));
        Assert.Equal([2], await SecondsAsync(second));
    }

    [Fact(Timeout = 10_000)]
    public async Task A_subscriber_that_falls_behind_gets_what_fit_then_hears_it_fell_behind_and_the_others_go_on()
    {
        var token = TestContext.Current.CancellationToken;
        var hub = new EventHub(capacity: 2);
        var slow = hub.Subscribe(token);
        var reading = hub.Subscribe(token).GetAsyncEnumerator(token);

        hub.Publish(At(1));
        Assert.True(await reading.MoveNextAsync());
        hub.Publish(At(2));
        Assert.True(await reading.MoveNextAsync());
        hub.Publish(At(3));
        hub.Publish(At(4));
        Assert.True(await reading.MoveNextAsync());
        Assert.Equal(3, reading.Current.Time.ToUnixTimeSeconds());

        var seen = new List<long>();
        var error = await Assert.ThrowsAsync<NaqelException>(async () =>
        {
            await foreach (var e in slow)
            {
                seen.Add(e.Time.ToUnixTimeSeconds());
            }
        });
        Assert.Equal(NaqelErrorCode.FellBehind, error.Code);
        Assert.Equal([1, 2], seen);
        Assert.True(hub.HasSubscribers);
        await reading.DisposeAsync();
    }

    [Fact(Timeout = 10_000)]
    public async Task Subscribing_after_the_end_ends_at_once_and_a_finished_subscriber_is_forgotten()
    {
        var token = TestContext.Current.CancellationToken;
        var hub = new EventHub(capacity: 10);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(token);
        var subscription = hub.Subscribe(stop.Token).GetAsyncEnumerator(stop.Token);
        var next = subscription.MoveNextAsync();
        await stop.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await next);
        await subscription.DisposeAsync();
        Assert.False(hub.HasSubscribers);

        hub.Complete();
        Assert.Empty(await SecondsAsync(hub.Subscribe(token)));
    }

    private static async Task<List<long>> SecondsAsync(IAsyncEnumerable<NaqelEvent> events)
    {
        var seconds = new List<long>();
        await foreach (var e in events)
        {
            seconds.Add(e.Time.ToUnixTimeSeconds());
        }
        return seconds;
    }
}
