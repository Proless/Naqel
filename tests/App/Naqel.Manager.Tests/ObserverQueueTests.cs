using Naqel.Plugins;

namespace Naqel.Manager.Tests;

/// <summary>
/// One observer's queue of events: a failure is the observer's own, and shutting down ends what it was doing.
/// </summary>
public sealed class ObserverQueueTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static JobEvent Completed(string id) => new(
        JobEventKind.Completed,
        new JobInfo { Id = id, Reference = new Uri("fake://" + id), Destination = new Uri("file:///downloads/"), Engine = "fake" },
        DateTimeOffset.UnixEpoch);

    [Fact]
    public async Task An_observers_failure_is_its_own_and_the_next_event_still_comes()
    {
        var failed = new List<string>();
        var observer = new Observer(jobEvent => jobEvent.Job.Id == "a" ? throw new InvalidOperationException("The service is down") : Task.CompletedTask);
        using var shutdown = new CancellationTokenSource();
        var queue = new ObserverQueue(observer, (_, jobEvent, ex) => failed.Add($"{jobEvent.Job.Id}: {ex.Message}"), shutdown.Token);

        queue.Post(Completed("a"));
        queue.Post(Completed("b"));
        await queue.StopAsync().WaitAsync(Token);

        Assert.Equal(["a: The service is down"], failed);
        Assert.Equal(["a", "b"], observer.Seen);
    }

    [Fact]
    public async Task Stopping_ends_an_observer_that_fails_as_naqel_shuts_down_without_a_failure()
    {
        // As the hand-over does when the manager it continues jobs with is gone, or a call it makes is canceled
        foreach (var gone in new Func<Exception>[] { () => new ObjectDisposedException("JobManager"), () => new OperationCanceledException() })
        {
            var failed = new List<string>();
            var working = new TaskCompletionSource();
            using var shutdown = new CancellationTokenSource();
            var observer = new Observer(async _ =>
            {
                working.SetResult();
                await Task.Delay(Timeout.Infinite, shutdown.Token).ContinueWith(_ => { }, TaskScheduler.Default);
                throw gone();
            });
            var queue = new ObserverQueue(observer, (_, jobEvent, ex) => failed.Add(ex.Message), shutdown.Token);

            queue.Post(Completed("a"));
            queue.Post(Completed("b"));
            await working.Task.WaitAsync(Token);
            await shutdown.CancelAsync();
            await queue.StopAsync().WaitAsync(Token);

            Assert.Empty(failed);
            Assert.Equal(["a"], observer.Seen);
        }
    }

    private sealed class Observer(Func<JobEvent, Task> onEvent) : IJobObserver
    {
        public List<string> Seen { get; } = [];

        public Task OnEventAsync(JobEvent jobEvent, CancellationToken cancellationToken)
        {
            Seen.Add(jobEvent.Job.Id);
            return onEvent(jobEvent);
        }
    }
}
