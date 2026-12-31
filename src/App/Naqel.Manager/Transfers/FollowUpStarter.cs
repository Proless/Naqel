using Naqel.Plugins;

namespace Naqel.Manager;

/// <summary>
/// Starts the follow-ups of a completed transfer, for its finished files that another resolver can handle, such as a torrent
/// file downloaded over HTTP, which BitTorrent can: when a transfer completes, each finished file, as a link into the transfer's destination, is offered to the
/// resolvers but the transfer's own and Naqel's, which would only copy it, and the first that can handle it gets a new transfer into
/// the same destination, unless the rules have another for it. Both transfers keep the other's id in their data. The manager
/// gives it the transfers that complete while follow-ups are on, in order, apart from the transfers' own work, so a follow-up never
/// fails or delays the transfer it follows; one that only moved files has none; a file that couldn't be continued says why in the transfer's data.
/// </summary>
internal sealed class FollowUpStarter(TransferManager manager) : ITransferObserver
{
    public async Task OnEventAsync(TransferEvent transferEvent, CancellationToken cancellationToken)
    {
        var transfer = transferEvent.Transfer;
        if (transferEvent.Kind != TransferEventKind.Completed || transfer.Move || !transfer.Destination.AbsoluteUri.EndsWith('/'))
        {
            return;
        }

        var continued = new List<string>();
        var problems = new List<string>();
        foreach (var file in transfer.Progress.Files.Where(file => file is { Done: true, Skipped: false }))
        {
            var source = new Uri(transfer.Destination, Escaped(PathOf(file)));
            var resolver = manager.Resolvers.FindHandlers(source, transfer.Destination).FirstOrDefault(resolver => resolver.Name != transfer.Resolver && resolver.Name != NaqelEngine.EngineName);
            if (resolver == null)
            {
                continue;
            }
            try
            {
                // One the rules placed goes on where they say for what it holds, or else beside the file it continues
                var next = await manager.AddAsync(manager.Prepare(resolver, source, transfer.Destination, transfer.ByRules ? transfer.Labels : null, writeMode: transfer.WriteMode,
                    with: next => next with { ByRules = transfer.ByRules, Folder = transfer.Folder, ContinuedFrom = transfer.Id }), cancellationToken).ConfigureAwait(false);
                continued.Add(next.Id);
            }
            catch (Exception ex) when (ex is ArgumentException or TransferException or InvalidOperationException)
            {
                problems.Add($"{file.Name}: {ex.Message}");
            }
        }
        if (continued.Count > 0)
        {
            await manager.NoteAsync(transfer.Id, noted => noted with { ContinuedAs = continued }, cancellationToken).ConfigureAwait(false);
        }
        if (problems.Count > 0)
        {
            await manager.NoteAsync(transfer.Id, noted => noted with { FollowUpProblem = string.Join('\n', problems) }, cancellationToken).ConfigureAwait(false);
        }
    }

    // A relative link to a path: Uri escapes what it must, such as spaces, but takes these as parts of a link
    private static string Escaped(string path) => path.Replace("%", "%25", StringComparison.Ordinal).Replace("#", "%23", StringComparison.Ordinal).Replace("?", "%3F", StringComparison.Ordinal);

    // Where the file is within the transfer's destination: its path, or for a transfer of one file the name it was saved under,
    // which may not be the name it had, as when a file was there already
    private static string PathOf(TransferFile file)
    {
        if (file.Path.Length > 0)
        {
            return file.Path;
        }
        var saved = file.Location?.TrimEnd('/', '\\');
        var slash = saved?.LastIndexOfAny(['/', '\\']) ?? -1;
        return saved is { Length: > 0 } && slash < saved.Length - 1 ? saved[(slash + 1)..] : file.Name;
    }
}
