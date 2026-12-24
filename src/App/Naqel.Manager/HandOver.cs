using Naqel.Plugins;

namespace Naqel.Manager;

/// <summary>
/// Continues a job's finished files that another resolver takes, such as a torrent file downloaded over HTTP, which
/// BitTorrent takes: when a job completes, each finished file, as a link into the job's destination, is offered to the
/// resolvers but the job's own and Naqel's, which would only copy it, and the first that takes it gets a new job into the
/// same destination, unless the rules have another for it. Both jobs keep the other's id in their data. The manager hands it the jobs that complete while
/// handing over is on, in order, apart from the jobs' own work, so continuing never fails or delays the job it continues;
/// a file that couldn't be continued says why in the job's data.
/// </summary>
internal sealed class HandOver(JobManager manager) : IJobObserver
{
    public async Task OnEventAsync(JobEvent jobEvent, CancellationToken cancellationToken)
    {
        var job = jobEvent.Job;
        if (jobEvent.Kind != JobEventKind.Completed || !job.Destination.AbsoluteUri.EndsWith('/'))
        {
            return;
        }

        var continued = new List<string>();
        var problems = new List<string>();
        foreach (var file in job.Progress.Files.Where(file => file.Done))
        {
            var reference = new Uri(job.Destination, Escaped(PathOf(file)));
            var resolver = manager.TakersOf(reference, job.Destination).FirstOrDefault(resolver => resolver.Name != job.Resolver && resolver.Name != NaqelEngine.EngineName);
            if (resolver == null)
            {
                continue;
            }
            try
            {
                // One the rules placed goes on where they say for what it holds, or else beside the file it continues
                var byRules = job.Data.ContainsKey(JobData.ByRules);
                var next = await manager.AddAsync(JobManager.Prepare(resolver, reference, job.Destination, byRules ? job.Labels : null, writeMode: job.WriteMode,
                    data: byRules ? job.Data.Where(kept => kept.Key is JobData.ByRules or JobData.Folder).ToDictionary() : null), cancellationToken).ConfigureAwait(false);
                await manager.SetDataAsync(next.Id, JobData.ContinuedFrom, job.Id, cancellationToken).ConfigureAwait(false);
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
            await manager.SetDataAsync(job.Id, JobData.HandOverProblem, string.Join('\n', problems), cancellationToken).ConfigureAwait(false);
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
