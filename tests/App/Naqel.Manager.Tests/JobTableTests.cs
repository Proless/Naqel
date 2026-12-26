using Naqel.Plugins;

namespace Naqel.Manager.Tests;

/// <summary>
/// The manager's jobs, as anyone outside its lock sees them.
/// </summary>
public sealed class JobTableTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static ManagedJob JobOf(string id) => new(
        new JobInfo { Id = id, Reference = new Uri("fake://" + id), Destination = new Uri("file:///downloads/"), Engine = "fake" }, engine: null, engineJobId: null);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Whoever_is_told_of_an_event_finds_the_jobs_as_it_left_them(bool together)
    {
        var jobs = new JobTable(new MemoryJobStore(), TimeProvider.System, Token);
        var (first, second) = (JobOf("a"), JobOf("b"));
        await jobs.UnderLockAsync(() =>
        {
            jobs.All.AddRange([first, second]);
            return Task.CompletedTask;
        }, Token);
        var seen = new List<string>();
        jobs.Emitted += happened => seen.Add($"{happened.Kind}: {string.Join(", ", jobs.Published.Select(job => $"{job.Id} {job.State}"))}");

        async Task Change()
        {
            await jobs.ChangeAsync(second, second.Info with { State = JobState.Paused }, JobEventKind.StateChanged);
            jobs.All.Remove(first);
            await jobs.ForgetAsync(first);
        }
        await jobs.UnderLockAsync(() => together ? jobs.TogetherAsync(Change) : Change(), Token);

        // Changes made together are told of once all are made
        Assert.Equal([together ? "StateChanged: b Paused" : "StateChanged: a Queued, b Paused", "Removed: b Paused"], seen);
    }
}
