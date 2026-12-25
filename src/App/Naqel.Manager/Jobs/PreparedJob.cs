using Naqel.Plugins;
using Naqel.Storage;

namespace Naqel.Manager;

/// <summary>
/// A job that was checked and can be added (<see cref="JobManager.AddManyAsync"/>).
/// </summary>
public sealed class PreparedJob
{
    private PreparedJob(JobInfo info, ITransferEngine engine)
    {
        Info = info;
        Engine = engine;
    }

    /// <summary>
    /// A job for one resolver that takes its link, with settings the resolver's jobs can have, which the caller checked.
    /// </summary>
    /// <exception cref="ArgumentException">The resolver's engine can't save to <paramref name="destination"/></exception>
    public static PreparedJob Create(JobResolver resolver, Uri reference, Uri destination, IEnumerable<string>? labels = null, JobLimits? limits = null,
        WriteMode writeMode = WriteMode.KeepBoth, IReadOnlyDictionary<string, string>? settings = null, IReadOnlyDictionary<string, string>? data = null)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        ArgumentNullException.ThrowIfNull(reference);
        ArgumentNullException.ThrowIfNull(destination);
        if (resolver.Engine.CannotSaveTo(destination) is { } why)
        {
            throw new ArgumentException(why, nameof(destination));
        }
        return new PreparedJob(new JobInfo
        {
            Id = Guid.NewGuid().ToString("N"),
            Reference = reference,
            Destination = destination,
            Engine = resolver.Engine.Name,
            Resolver = resolver.Name,
            Limits = limits ?? JobLimits.None,
            WriteMode = writeMode,
            Settings = new Dictionary<string, string>(settings ?? new Dictionary<string, string>(), StringComparer.Ordinal),
            Labels = new HashSet<string>(labels ?? [], StringComparer.Ordinal),
            Data = new Dictionary<string, string>(data ?? new Dictionary<string, string>(), StringComparer.Ordinal)
        }, resolver.Engine);
    }

    /// <summary>The job as it will be, but for when it's added.</summary>
    internal JobInfo Info { get; }

    /// <summary>The engine that will run it.</summary>
    internal ITransferEngine Engine { get; }
}
