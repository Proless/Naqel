using Naqel.Plugins;

namespace Naqel.Manager;

/// <summary>
/// Starts the follow-ups of a completed job, for its finished files that another resolver can handle, such as a torrent
/// file downloaded over HTTP, which BitTorrent can: when a job completes, each finished file, as a link into the job's destination, is offered to the
/// resolvers but the job's own and Naqel's, which would only copy it, and the first that can handle it gets a new job into
/// the same destination, unless the rules have another for it. Both jobs keep the other's id in their data. The manager
/// gives it the jobs that complete while follow-ups are on, in order, apart from the jobs' own work, so a follow-up never
/// fails or delays the job it follows; one that only moved files has none; a file that couldn't be continued says why in the job's data.
/// </summary>
internal sealed class FollowUpStarter(JobManager manager) : IJobObserver
{
    public async Task OnEventAsync(JobEvent jobEvent, CancellationToken cancellationToken)
    {
        var job = jobEvent.Job;
        if (jobEvent.Kind != JobEventKind.Completed || job.Move || !job.Destination.AbsoluteUri.EndsWith('/'))
        {
            return;
        }

        var continued = new List<string>();
        var problems = new List<string>();
        foreach (var file in job.Progress.Files.Where(file => file.Done))
        {
            var reference = new Uri(job.Destination, Escaped(PathOf(file)));
            var resolver = manager.Resolvers.FindHandlers(reference, job.Destination).FirstOrDefault(resolver => resolver.Name != job.Resolver && resolver.Name != NaqelEngine.EngineName);
            if (resolver == null)
            {
                continue;
            }
            try
            {
                // One the rules placed goes on where they say for what it holds, or else beside the file it continues
                var byRules = job.Data.ContainsKey(JobData.ByRules);
                var data = job.Data.Where(kept => kept.Key is JobData.ByRules or JobData.Folder).ToDictionary();
                data[JobData.ContinuedFrom] = job.Id;
                var next = await manager.AddAsync(manager.Prepare(resolver, reference, job.Destination, byRules ? job.Labels : null, writeMode: job.WriteMode, data: data), cancellationToken).ConfigureAwait(false);
                continued.Add(next.Id);
            }
            catch (Exception ex) when (ex is ArgumentException or TransferException or InvalidOperationException)
            {
                problems.Add($"{file.Name}: {ex.Message}");
            }
        }
        if (continued.Count > 0)
        {
            await manager.SetDataAsync(job.Id, JobData.ContinuedAs, string.Join(',', continued), cancellationToken).ConfigureAwait(false);
        }
        if (problems.Count > 0)
        {
            await manager.SetDataAsync(job.Id, JobData.FollowUpProblem, string.Join('\n', problems), cancellationToken).ConfigureAwait(false);
        }
    }

    // A relative link to a path: Uri escapes what it must, such as spaces, but takes these as parts of a link
    private static string Escaped(string path) => path.Replace("%", "%25", StringComparison.Ordinal).Replace("#", "%23", StringComparison.Ordinal).Replace("?", "%3F", StringComparison.Ordinal);

    // Where the file is within the job's destination: its path, or for a job of one file the name it was saved under,
    // which may not be the name it had, as when a file was there already
    private static string PathOf(JobFile file)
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
