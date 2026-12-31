using Naqel.Plugins;

namespace Naqel.Manager;

/// <summary>
/// A plugin, or one of its engines, can't be taken away while transfers that use it run.
/// </summary>
public sealed class PluginInUseException : InvalidOperationException
{
    /// <summary>
    /// The exception, without transfers.
    /// </summary>
    public PluginInUseException() : this("The plugin is in use", [])
    {
    }

    /// <summary>
    /// The exception, without transfers.
    /// </summary>
    public PluginInUseException(string message) : this(message, [])
    {
    }

    /// <summary>
    /// The exception, without transfers, and what caused it.
    /// </summary>
    public PluginInUseException(string message, Exception innerException) : base(message, innerException)
    {
        Transfers = [];
    }

    /// <summary>
    /// The exception, with the transfers that use the plugin.
    /// </summary>
    public PluginInUseException(string message, IReadOnlyList<TransferInfo> transfers) : base(message)
    {
        Transfers = transfers ?? throw new ArgumentNullException(nameof(transfers));
    }

    /// <summary>
    /// The running transfers that use the plugin.
    /// </summary>
    public IReadOnlyList<TransferInfo> Transfers { get; }
}
