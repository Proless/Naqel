namespace Naqel.Plugins;

/// <summary>
/// Where a job's content comes from, by which the manager counts how many jobs run at once from there: the host in its
/// link, unless its engine (<see cref="ITransferEngine.HostOf"/>) or the site's resolver (<see cref="ISiteHost"/>) says
/// another, such as the service that fetches a file host's files.
/// </summary>
/// <param name="Name">What the jobs from there have in common, such as <c>files.example.com</c></param>
public sealed record JobHost(string Name)
{
    /// <summary>
    /// How many jobs may run at once from there, instead of what the user's settings say for every host, or <c>null</c>
    /// for what they say.
    /// </summary>
    public int? MaxActiveJobs { get; init; }
}

/// <summary>
/// What a source resolver (<see cref="ISourceResolver"/>) implements too when its links' content comes from another host
/// than the one in them, or from one that lets only so many jobs run at once, such as a file host's free downloads.
/// </summary>
public interface ISiteHost
{
    /// <summary>
    /// Where a job for <paramref name="reference"/>, a link the resolver handles, gets its content from, or <c>null</c>
    /// for the host in the link. Asked whenever a queued job may start, so it's quick, without a request.
    /// </summary>
    JobHost? HostOf(Uri reference);
}
