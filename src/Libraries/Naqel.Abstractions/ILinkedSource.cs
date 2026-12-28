using System;
using System.Collections.Generic;

namespace Naqel;

/// <summary>
/// A source that can say which links lead to its content, such as a file host's link and the one its file is downloaded from.
/// </summary>
/// <remarks>
/// They're to be shown to the user, or copied, so an app asks for them only then: a link that needs no signing in is as good
/// as the file, and doesn't belong in a log or a database.
/// </remarks>
public interface ILinkedSource : ITransferSource
{
    /// <summary>
    /// The links as they're known now, each what the one before led to; more once the content was read, and others once one
    /// expired. Quick, as it asks nobody, and safe to read from any thread.
    /// </summary>
    IReadOnlyList<SourceLink> Links { get; }
}

/// <summary>
/// A link that leads to a source's content.
/// </summary>
/// <param name="Link">The link</param>
/// <param name="IsDirect">Whether the content itself is read from it, rather than another link that leads there</param>
public sealed record SourceLink(Uri Link, bool IsDirect);
