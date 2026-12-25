using Naqel.Plugins;

namespace Naqel.Manager;

/// <summary>
/// A plugin, or one of its engines, can't be taken away while jobs that use it run.
/// </summary>
public sealed class PluginInUseException : InvalidOperationException
{
    /// <summary>
    /// The exception, without jobs.
    /// </summary>
    public PluginInUseException() : this("The plugin is in use", [])
    {
    }

    /// <summary>
    /// The exception, without jobs.
    /// </summary>
    public PluginInUseException(string message) : this(message, [])
    {
    }

    /// <summary>
    /// The exception, without jobs, and what caused it.
    /// </summary>
    public PluginInUseException(string message, Exception innerException) : base(message, innerException)
    {
        Jobs = [];
    }

    /// <summary>
    /// The exception, with the jobs that use the plugin.
    /// </summary>
    public PluginInUseException(string message, IReadOnlyList<JobInfo> jobs) : base(message)
    {
        Jobs = jobs ?? throw new ArgumentNullException(nameof(jobs));
    }

    /// <summary>
    /// The running jobs that use the plugin.
    /// </summary>
    public IReadOnlyList<JobInfo> Jobs { get; }
}
