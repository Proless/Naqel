namespace Naqel.Plugins;

/// <summary>
/// Reads a small file a link leads to, such as a torrent file on the web or in a storage location, as Naqel's own engine
/// would, for a resolver that needs what's in it: <c>context.Get&lt;ILinkReader&gt;()</c>.
/// </summary>
public interface ILinkReader
{
    /// <summary>
    /// What's in the file.
    /// </summary>
    /// <param name="link">A link to one file that Naqel can download, or that's in one of its locations</param>
    /// <param name="maxBytes">The most bytes it may have</param>
    /// <param name="cancellationToken">Stops reading</param>
    /// <exception cref="TransferException">It can't be read, isn't one file, or has more bytes than
    /// <paramref name="maxBytes"/></exception>
    Task<byte[]> ReadAsync(Uri link, int maxBytes, CancellationToken cancellationToken);
}
