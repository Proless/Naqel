namespace Naqel.Plugins;

/// <summary>
/// The links a transfer's file comes from, besides the one the transfer was added with.
/// </summary>
/// <param name="Path">Where the file belongs within the transfer, as <see cref="TransferFile.Path"/>; empty for a transfer of one file, or for
/// links to all of the transfer</param>
/// <param name="Name">The file's name, to show; empty for links to all of the transfer</param>
/// <param name="Links">The links, each what the one before led to</param>
public sealed record TransferFileLinks(string Path, string Name, IReadOnlyList<SourceLink> Links);
