using Naqel.Plugins;

namespace Naqel.Manager;

/// <summary>
/// What a job's state means to the manager.
/// </summary>
internal static class JobStateExtensions
{
    /// <summary>Whether a job in this state holds a place among those that transfer at once.</summary>
    public static bool IsActive(this JobState state) =>
        state is JobState.Preparing or JobState.Checking or JobState.Transferring or JobState.Saving or JobState.AwaitingResponse;

    /// <summary>Whether a job in this state is running: its engine works on it, or its completion steps run.</summary>
    public static bool IsRunning(this JobState state) => state.IsActive() || state is JobState.Finishing or JobState.Seeding;

    /// <summary>Whether a job is done with all it has, whether or not it still shares it.</summary>
    public static bool IsCompleted(this JobInfo job) =>
        job.State is JobState.Completed or JobState.Seeding || job.State == JobState.Paused && job.Progress.ContentComplete;
}
