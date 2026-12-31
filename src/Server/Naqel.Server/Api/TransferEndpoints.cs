using Microsoft.AspNetCore.Http.HttpResults;
using Naqel.Contracts;
using Naqel.Plugins;

namespace Naqel.Server.Api;

/// <summary>
/// <see cref="ITransferOperations"/> under <c>/transfers</c>.
/// </summary>
internal static class TransferEndpoints
{
    public static void MapTransfers(this IEndpointRouteBuilder api)
    {
        var transfers = api.MapGroup("/transfers").WithTags("Transfers");

        transfers.MapGet("/", (INaqel naqel, CancellationToken cancellationToken) => naqel.Transfers.ListAsync(cancellationToken))
            .WithName("ListTransfers").WithSummary("Every transfer, in the order they were added.");

        transfers.MapGet("/speed", (INaqel naqel, CancellationToken cancellationToken) => naqel.Transfers.GetSpeedHistoryAsync(cancellationToken))
            .WithName("GetSpeedHistory").WithSummary("How fast all transfers together went over the last five minutes, the oldest first.");

        transfers.MapGet("/{transferId}", (string transferId, INaqel naqel, CancellationToken cancellationToken) => naqel.Transfers.GetAsync(transferId, cancellationToken))
            .WithName("GetTransfer").WithSummary("One transfer.");

        transfers.MapPost("/", async Task<Created<TransferInfo>> (AddTransferRequest request, INaqel naqel, HttpContext context, CancellationToken cancellationToken) =>
        {
            var transfer = await naqel.Transfers.AddAsync(request, cancellationToken).ConfigureAwait(false);
            return TypedResults.Created($"{context.Request.PathBase}/api/{NaqelServer.ApiVersion}/transfers/{Uri.EscapeDataString(transfer.Id)}", transfer);
        }).WithName("AddTransfer").WithSummary("Adds a transfer, which waits in the queue until it may start.");

        transfers.MapPost("/batch", (AddTransferRequest[] requests, INaqel naqel, CancellationToken cancellationToken) => naqel.Transfers.AddManyAsync(requests, cancellationToken))
            .WithName("AddTransfers").WithSummary("Adds several transfers in one step, saying for each whether it was added, or why not; a request that ends before that step adds none.");

        transfers.MapPost("/inspect", (InspectLinkRequest request, INaqel naqel, CancellationToken cancellationToken) => naqel.Transfers.InspectAsync(request, cancellationToken))
            .WithName("InspectLink").WithSummary("Has the resolver a transfer for a link would go to look at it first, such as for a video's title and the qualities it has.");

        transfers.MapPost("/files", (string name, Stream content, INaqel naqel, CancellationToken cancellationToken) => naqel.Transfers.StoreFileAsync(name, content, cancellationToken))
            .Accepts<Stream>("application/octet-stream")
            .WithName("StoreFile").WithSummary("Stores a small file from the user's own device, such as a torrent file, and says the link to add a transfer for it by.");

        transfers.MapPut("/{transferId}/resolver", (string transferId, SetResolverRequest request, INaqel naqel, CancellationToken cancellationToken) =>
            Endpoints.Done(naqel.Transfers.SetResolverAsync(transferId, request.Resolver, cancellationToken)))
            .WithName("SetTransferResolver").WithSummary("Has a transfer that doesn't run go to another resolver, starting over.");

        transfers.MapGet("/{transferId}/view", (string transferId, INaqel naqel, CancellationToken cancellationToken) => naqel.Transfers.GetViewAsync(transferId, cancellationToken))
            .WithName("GetTransferView").WithSummary("What a transfer is doing now, as its engine shows it, such as a torrent's peers and trackers.");
        transfers.MapGet("/{transferId}/links", (string transferId, INaqel naqel, CancellationToken cancellationToken) => naqel.Transfers.GetLinksAsync(transferId, cancellationToken))
            .WithName("GetTransferLinks").WithSummary("The links a transfer gets its files from, besides the one it was added with, such as the direct link of a file host's file.");

        transfers.MapPost("/{transferId}/pause", (string transferId, INaqel naqel, CancellationToken cancellationToken) =>
            Endpoints.Done(naqel.Transfers.PauseAsync(transferId, cancellationToken)))
            .WithName("PauseTransfer").WithSummary("Pauses a transfer, so it continues where it stopped when resumed.");

        transfers.MapPost("/{transferId}/resume", (string transferId, INaqel naqel, CancellationToken cancellationToken) =>
            Endpoints.Done(naqel.Transfers.ResumeAsync(transferId, cancellationToken)))
            .WithName("ResumeTransfer").WithSummary("Continues a paused transfer, or tries a failed one again.");

        transfers.MapPost("/pause", (string[] transferIds, INaqel naqel, CancellationToken cancellationToken) => naqel.Transfers.PauseManyAsync(transferIds, cancellationToken))
            .WithName("PauseTransfers").WithSummary("Pauses several transfers, each by itself, and says which it couldn't, and why.");

        transfers.MapPost("/resume", (string[] transferIds, INaqel naqel, CancellationToken cancellationToken) => naqel.Transfers.ResumeManyAsync(transferIds, cancellationToken))
            .WithName("ResumeTransfers").WithSummary("Continues several transfers, or tries them again, each by itself, and says which it couldn't, and why.");

        transfers.MapPost("/remove", (string[] transferIds, INaqel naqel, CancellationToken cancellationToken, bool deleteData = false) =>
            naqel.Transfers.RemoveManyAsync(transferIds, deleteData, cancellationToken))
            .WithName("RemoveTransfers").WithSummary("Stops several transfers for good and forgets them, each by itself, and says which it couldn't, and why; with deleteData, what they transferred is deleted too.");

        transfers.MapDelete("/{transferId}", (string transferId, INaqel naqel, CancellationToken cancellationToken, bool deleteData = false) =>
            Endpoints.Done(naqel.Transfers.RemoveAsync(transferId, deleteData, cancellationToken)))
            .WithName("RemoveTransfer").WithSummary("Stops a transfer for good and forgets it; with deleteData, what it transferred is deleted too.");

        transfers.MapPut("/{transferId}/limits", (string transferId, TransferLimits limits, INaqel naqel, CancellationToken cancellationToken) =>
            Endpoints.Done(naqel.Transfers.SetLimitsAsync(transferId, limits, cancellationToken)))
            .WithName("SetTransferLimits").WithSummary("Changes a transfer's own limits, also while it runs.");

        transfers.MapPut("/{transferId}/labels", (string transferId, string[] labels, INaqel naqel, CancellationToken cancellationToken) =>
            Endpoints.Done(naqel.Transfers.SetLabelsAsync(transferId, labels, cancellationToken)))
            .WithName("SetTransferLabels").WithSummary("Replaces a transfer's labels.");
    }
}
