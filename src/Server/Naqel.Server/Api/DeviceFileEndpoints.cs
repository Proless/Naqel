using Naqel.Contracts;

namespace Naqel.Server.Api;

/// <summary>
/// <see cref="IDeviceFileOperations"/> under <c>/device-files</c>.
/// </summary>
internal static class DeviceFileEndpoints
{
    public static void MapDeviceFiles(this IEndpointRouteBuilder api)
    {
        var files = api.MapGroup("/device-files").WithTags("Device files");

        files.MapPost("/", (AddDeviceFilesRequest request, INaqel naqel, CancellationToken cancellationToken) => naqel.DeviceFiles.AddAsync(request, cancellationToken))
            .WithName("AddDeviceFiles").WithSummary("Announces files of the user's device, with a link to add a transfer for each file or folder. They're sent once a transfer reads them, and forgotten with it, or after a day without one.");

        files.MapGet("/{id}", (string id, INaqel naqel, CancellationToken cancellationToken) => naqel.DeviceFiles.GetAsync(id, cancellationToken))
            .WithName("GetDeviceFiles").WithSummary("Files that were announced, such as to compare those the user chose again.");

        files.MapPost("/next", async (NextDeviceRangeRequest request, INaqel naqel, IHostApplicationLifetime lifetime, CancellationToken cancellationToken) =>
        {
            // So the server doesn't wait for it to stop
            using var either = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lifetime.ApplicationStopping);
            try
            {
                return await naqel.DeviceFiles.NextAsync(request, either.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return new NextDeviceRange(null, []);
            }
        }).WithName("GetNextDeviceRange").WithSummary("Waits until a transfer wants part of these files, for 25 seconds at most, after which it's to be asked again. Transfers wait for files nobody has asked this for in a minute.");

        files.MapPut("/{id}/{file:int}", async (string id, int file, long offset, Stream content, INaqel naqel, IHostApplicationLifetime lifetime, CancellationToken cancellationToken) =>
        {
            using var either = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lifetime.ApplicationStopping);
            return await Endpoints.Done(naqel.DeviceFiles.SendAsync(id, file, offset, content, either.Token)).ConfigureAwait(false);
        }).Accepts<Stream>("application/octet-stream")
            .WithName("SendDeviceRange").WithSummary("Sends the part of a file that was asked for, and ends once the transfer has read it. What's missing where it breaks off is asked for again.");

        files.MapPost("/{id}/{file:int}/refuse", (string id, int file, INaqel naqel, CancellationToken cancellationToken) => Endpoints.Done(naqel.DeviceFiles.RefuseAsync(id, file, cancellationToken)))
            .WithName("RefuseDeviceFile").WithSummary("Says that a file can't be sent, as it was changed or deleted on the device.");
    }
}
