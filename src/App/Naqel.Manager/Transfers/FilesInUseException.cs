using Naqel.Plugins;

namespace Naqel.Manager;

/// <summary>
/// Files can't be moved, as transfers that aren't completed read or save them, or one that shares them is to lose them.
/// </summary>
public sealed class FilesInUseException : InvalidOperationException
{
    /// <summary>
    /// Files that are in use.
    /// </summary>
    public FilesInUseException() : this("The files are in use", [])
    {
    }

    /// <summary>
    /// Files that are in use, with <paramref name="message"/> saying so.
    /// </summary>
    public FilesInUseException(string message) : this(message, [])
    {
    }

    /// <summary>
    /// Files that are in use, with <paramref name="message"/> saying so, caused by <paramref name="innerException"/>.
    /// </summary>
    public FilesInUseException(string message, Exception innerException) : base(message, innerException)
    {
        Transfers = [];
    }

    /// <summary>
    /// Files that <paramref name="transfers"/> use, with <paramref name="message"/> saying so.
    /// </summary>
    public FilesInUseException(string message, IReadOnlyList<TransferInfo> transfers) : base(message)
    {
        Transfers = transfers;
    }

    /// <summary>
    /// The transfers that use the files.
    /// </summary>
    public IReadOnlyList<TransferInfo> Transfers { get; }

    /// <summary>
    /// Whether the transfers are completed and only share what they have, such as torrents.
    /// </summary>
    public bool Sharing { get; init; }
}
