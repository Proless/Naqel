using System.Diagnostics;
using System.Text.Json;
using Naqel.Plugins;

namespace Naqel.Manager;

/// <summary>
/// The links jobs got their files from (<see cref="IEngineJob.GetLinksAsync"/>), kept with each job until it's removed. They're
/// kept as secrets are, as whoever has a direct link has the file.
/// </summary>
/// <param name="secrets">Where they're kept</param>
internal sealed class JobLinks(ISecretStore secrets)
{
    private const string Key = "links";

    /// <summary>What's kept of a job's links; none where that can't be read.</summary>
    public async Task<IReadOnlyList<JobFileLinks>> OfAsync(string jobId, CancellationToken cancellationToken)
    {
        try
        {
            return await secrets.GetAsync(ScopeOf(jobId), Key, cancellationToken).ConfigureAwait(false) is { } kept ? JsonSerializer.Deserialize<List<JobFileLinks>>(kept) ?? [] : [];
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Trace.TraceWarning($"The links of the job {jobId} couldn't be read: {ex.Message}");
            return [];
        }
    }

    /// <summary>
    /// Keeps a job's links instead of those kept before, unless there are none; a job doesn't fail where they can't be kept.
    /// </summary>
    public async Task KeepAsync(string jobId, Func<CancellationToken, Task<IReadOnlyList<JobFileLinks>>> linksNow, CancellationToken cancellationToken)
    {
        try
        {
            var links = await linksNow(cancellationToken).ConfigureAwait(false);
            if (links.Count == 0)
            {
                return;
            }
            await secrets.SetAsync(ScopeOf(jobId), Key, JsonSerializer.Serialize(links), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Trace.TraceWarning($"The links of the job {jobId} couldn't be kept: {ex.Message}");
        }
    }

    /// <summary>Forgets a job's links, as it's removed or starts over with another resolver.</summary>
    public Task ForgetAsync(string jobId, CancellationToken cancellationToken) => secrets.DeleteScopeAsync(ScopeOf(jobId), cancellationToken);

    private static string ScopeOf(string jobId) => $"naqel.job:{jobId}";
}
