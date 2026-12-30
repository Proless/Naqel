namespace Naqel.Plugins;

/// <summary>
/// The links a job's file comes from, besides the one the job was added with.
/// </summary>
/// <param name="Path">Where the file belongs within the job, as <see cref="JobFile.Path"/>; empty for a job of one file, or for
/// links to all of the job</param>
/// <param name="Name">The file's name, to show; empty for links to all of the job</param>
/// <param name="Links">The links, each what the one before led to</param>
public sealed record JobFileLinks(string Path, string Name, IReadOnlyList<SourceLink> Links);
