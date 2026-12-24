using Naqel.Plugins;

namespace Naqel.Manager;

/// <summary>
/// Says where a job goes that was added for the rules to place (<see cref="JobData.ByRules"/>), once its engine knows
/// what it holds.
/// </summary>
public interface IJobPlacement
{
    /// <summary>
    /// Where <paramref name="job"/> goes, or <c>null</c> to leave it where it goes already. It's asked while the job runs,
    /// from any thread, and only once.
    /// </summary>
    /// <param name="job">The job</param>
    /// <param name="engine">The engine that runs it, which may not save everywhere</param>
    /// <param name="content">What it holds</param>
    Uri? Place(JobInfo job, ITransferEngine engine, JobContent content);
}
