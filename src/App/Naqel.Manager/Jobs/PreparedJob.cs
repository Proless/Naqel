using Naqel.Plugins;

namespace Naqel.Manager;

/// <summary>
/// A job that <see cref="JobManager"/> checked, and that can be added (<see cref="JobManager.AddManyAsync"/>).
/// </summary>
public sealed class PreparedJob
{
    internal PreparedJob(JobInfo info, ITransferEngine engine)
    {
        Info = info;
        Engine = engine;
    }

    /// <summary>The job as it will be, but for when it's added.</summary>
    internal JobInfo Info { get; }

    /// <summary>The engine that will run it.</summary>
    internal ITransferEngine Engine { get; }
}
