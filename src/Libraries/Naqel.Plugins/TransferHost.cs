namespace Naqel.Plugins;

/// <summary>
/// One end of a transfer, its source or its destination, by which the manager counts how many transfers run at once with it: a
/// storage location, or the host in a link, unless for a source its engine (<see cref="ITransferEngine.HostOf"/>) or the
/// site's resolver (<see cref="ISiteHost"/>) says another, such as the service that fetches a file host's files. A transfer
/// starts once both its ends have room.
/// </summary>
/// <param name="Name">What the transfers with it have in common, such as <c>files.example.com</c></param>
public sealed record TransferHost(string Name)
{
    /// <summary>
    /// How many transfers may run at once with it, 0 for any number, instead of what the user's settings say for every one, or
    /// <c>null</c> for what they say.
    /// </summary>
    public int? MaxActiveTransfers { get; init; }
}

/// <summary>
/// What a source resolver (<see cref="ISourceResolver"/>) implements too when its links' content comes from another host
/// than the one in them, or from one that lets only so many transfers run at once, such as a file host's free downloads.
/// </summary>
public interface ISiteHost
{
    /// <summary>
    /// Where a transfer for <paramref name="source"/>, a link the resolver handles, gets its content from, or <c>null</c>
    /// for the host in the link. Asked whenever a queued transfer may start, so it's quick, without a request.
    /// </summary>
    TransferHost? HostOf(Uri source);
}
