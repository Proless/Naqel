using Microsoft.AspNetCore.Http.HttpResults;
using Naqel.Contracts;
using Naqel.Plugins;

namespace Naqel.Server.Api;

/// <summary>
/// <see cref="IJobOperations"/> under <c>/jobs</c>.
/// </summary>
internal static class JobEndpoints
{
    public static void MapJobs(this IEndpointRouteBuilder api)
    {
        var jobs = api.MapGroup("/jobs").WithTags("Jobs");

        jobs.MapGet("/", (INaqel naqel, CancellationToken cancellationToken) => naqel.Jobs.ListAsync(cancellationToken))
            .WithName("ListJobs").WithSummary("Every job, in the order they were added.");

        jobs.MapGet("/speed", (INaqel naqel, CancellationToken cancellationToken) => naqel.Jobs.GetSpeedHistoryAsync(cancellationToken))
            .WithName("GetSpeedHistory").WithSummary("How fast all jobs together went over the last five minutes, the oldest first.");

        jobs.MapGet("/{jobId}", (string jobId, INaqel naqel, CancellationToken cancellationToken) => naqel.Jobs.GetAsync(jobId, cancellationToken))
            .WithName("GetJob").WithSummary("One job.");

        jobs.MapPost("/", async Task<Created<JobInfo>> (AddJobRequest request, INaqel naqel, HttpContext context, CancellationToken cancellationToken) =>
        {
            var job = await naqel.Jobs.AddAsync(request, cancellationToken).ConfigureAwait(false);
            return TypedResults.Created($"{context.Request.PathBase}/api/{NaqelServer.ApiVersion}/jobs/{Uri.EscapeDataString(job.Id)}", job);
        }).WithName("AddJob").WithSummary("Adds a job, which waits in the queue until it may start.");

        jobs.MapPost("/batch", (AddJobRequest[] requests, INaqel naqel, CancellationToken cancellationToken) => naqel.Jobs.AddManyAsync(requests, cancellationToken))
            .WithName("AddJobs").WithSummary("Adds several jobs in one step, saying for each whether it was added, or why not; a request that ends before that step adds none.");

        jobs.MapPost("/inspect", (InspectLinkRequest request, INaqel naqel, CancellationToken cancellationToken) => naqel.Jobs.InspectAsync(request, cancellationToken))
            .WithName("InspectLink").WithSummary("Has the resolver a job for a link would go to look at it first, such as for a video's title and the qualities it has.");

        jobs.MapPost("/files", (string name, Stream content, INaqel naqel, CancellationToken cancellationToken) => naqel.Jobs.StoreFileAsync(name, content, cancellationToken))
            .Accepts<Stream>("application/octet-stream")
            .WithName("StoreFile").WithSummary("Stores a small file from the user's own device, such as a torrent file, and says the link to add a job for it by.");

        jobs.MapPut("/{jobId}/resolver", (string jobId, SetResolverRequest request, INaqel naqel, CancellationToken cancellationToken) =>
            Endpoints.Done(naqel.Jobs.SetResolverAsync(jobId, request.Resolver, cancellationToken)))
            .WithName("SetJobResolver").WithSummary("Has a job that doesn't run go to another resolver, starting over.");

        jobs.MapGet("/{jobId}/view", (string jobId, INaqel naqel, CancellationToken cancellationToken) => naqel.Jobs.GetViewAsync(jobId, cancellationToken))
            .WithName("GetJobView").WithSummary("What a job is doing now, as its engine shows it, such as a torrent's peers and trackers.");
        jobs.MapGet("/{jobId}/links", (string jobId, INaqel naqel, CancellationToken cancellationToken) => naqel.Jobs.GetLinksAsync(jobId, cancellationToken))
            .WithName("GetJobLinks").WithSummary("The links a job gets its files from, besides the one it was added with, such as the direct link of a file host's file.");

        jobs.MapPost("/{jobId}/pause", (string jobId, INaqel naqel, CancellationToken cancellationToken) =>
            Endpoints.Done(naqel.Jobs.PauseAsync(jobId, cancellationToken)))
            .WithName("PauseJob").WithSummary("Pauses a job, so it continues where it stopped when resumed.");

        jobs.MapPost("/{jobId}/resume", (string jobId, INaqel naqel, CancellationToken cancellationToken) =>
            Endpoints.Done(naqel.Jobs.ResumeAsync(jobId, cancellationToken)))
            .WithName("ResumeJob").WithSummary("Continues a paused job, or tries a failed one again.");

        jobs.MapPost("/pause", (string[] jobIds, INaqel naqel, CancellationToken cancellationToken) => naqel.Jobs.PauseManyAsync(jobIds, cancellationToken))
            .WithName("PauseJobs").WithSummary("Pauses several jobs, each by itself, and says which it couldn't, and why.");

        jobs.MapPost("/resume", (string[] jobIds, INaqel naqel, CancellationToken cancellationToken) => naqel.Jobs.ResumeManyAsync(jobIds, cancellationToken))
            .WithName("ResumeJobs").WithSummary("Continues several jobs, or tries them again, each by itself, and says which it couldn't, and why.");

        jobs.MapPost("/remove", (string[] jobIds, INaqel naqel, CancellationToken cancellationToken, bool deleteData = false) =>
            naqel.Jobs.RemoveManyAsync(jobIds, deleteData, cancellationToken))
            .WithName("RemoveJobs").WithSummary("Stops several jobs for good and forgets them, each by itself, and says which it couldn't, and why; with deleteData, what they transferred is deleted too.");

        jobs.MapDelete("/{jobId}", (string jobId, INaqel naqel, CancellationToken cancellationToken, bool deleteData = false) =>
            Endpoints.Done(naqel.Jobs.RemoveAsync(jobId, deleteData, cancellationToken)))
            .WithName("RemoveJob").WithSummary("Stops a job for good and forgets it; with deleteData, what it transferred is deleted too.");

        jobs.MapPut("/{jobId}/limits", (string jobId, JobLimits limits, INaqel naqel, CancellationToken cancellationToken) =>
            Endpoints.Done(naqel.Jobs.SetLimitsAsync(jobId, limits, cancellationToken)))
            .WithName("SetJobLimits").WithSummary("Changes a job's own limits, also while it runs.");

        jobs.MapPut("/{jobId}/labels", (string jobId, string[] labels, INaqel naqel, CancellationToken cancellationToken) =>
            Endpoints.Done(naqel.Jobs.SetLabelsAsync(jobId, labels, cancellationToken)))
            .WithName("SetJobLabels").WithSummary("Replaces a job's labels.");
    }
}
