namespace Naqel.Plugins;

/// <summary>
/// Sources over HTTP and HTTPS, read as Naqel reads its own: in parallel parts, resumed where they broke off, and noticing
/// content that changed. For a plugin whose service hands out links to its files, which then needs no HTTP of its own.
/// </summary>
/// <remarks>
/// A link to a website the user signed in to under Accounts is asked for with that sign-in, which the plugin never sees, unless
/// the plugin sends a <c>Cookie</c> or <c>Authorization</c> header of its own.
/// </remarks>
public interface IHttpSources
{
    /// <summary>
    /// What <paramref name="link"/> leads to, as a source a resolver answers with, or that a source of the plugin's own
    /// reads from. Nothing is asked of the server until it's read.
    /// </summary>
    /// <param name="link">An <c>http</c> or <c>https</c> link to the content itself</param>
    /// <param name="options">How it's asked for and described, or <c>null</c> for the link alone</param>
    /// <exception cref="ArgumentException"><paramref name="link"/> is no such link, or a header can't be sent</exception>
    ILinkedSource SourceOf(Uri link, HttpLinkOptions? options = null);
}

/// <summary>
/// How a link's content is asked for and described, for services whose links expire, need a header, or don't say what they lead to.
/// </summary>
public sealed record HttpLinkOptions
{
    /// <summary>
    /// What the content is, for <see cref="SourceInfo.Identity"/>, such as <c>drive:1AbC</c>, instead of the link. A
    /// transfer goes on only with a source of the same identity, so one that stays lets it resume with another link.
    /// </summary>
    public string? Identity { get; init; }

    /// <summary>
    /// The file's name, for <see cref="SourceInfo.Name"/>, instead of the server's or the link's.
    /// </summary>
    public string? Name { get; init; }

    /// <summary>
    /// Headers to send with each request, such as <c>Referer</c> or <c>Authorization</c>. Where the server redirects, all
    /// but <c>Authorization</c>, and <c>Cookie</c> at another site, go there too. Naqel sets those that ask for a part of the content or say how it's encoded.
    /// </summary>
    public IReadOnlyDictionary<string, string> Headers { get; init; } = new Dictionary<string, string>();

    /// <summary>
    /// Gets a new link when the server refuses the current one (401, 403 or 410), as it does once a signed link expired.
    /// Parts that are read at the same time share the new one.
    /// </summary>
    public Func<CancellationToken, Task<Uri>>? Refresh { get; init; }
}
