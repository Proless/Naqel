using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;
using Naqel.Contracts;

namespace Naqel.Server.Api;

/// <summary>
/// <see cref="ILocationOperations"/> under <c>/locations</c>, and the kinds of storage under <c>/storage-kinds</c>.
/// </summary>
internal static class LocationEndpoints
{
    public static void MapLocations(this IEndpointRouteBuilder api)
    {
        api.MapGet("/storage-kinds", (INaqel naqel, CancellationToken cancellationToken) => naqel.Locations.ListKindsAsync(cancellationToken))
            .WithTags("Locations").WithName("ListStorageKinds")
            .WithSummary("The kinds of storage a location can be, and the settings each needs.");

        var locations = api.MapGroup("/locations").WithTags("Locations");

        locations.MapGet("/", (INaqel naqel, CancellationToken cancellationToken) => naqel.Locations.ListAsync(cancellationToken))
            .WithName("ListLocations").WithSummary("Every storage location, in the order they were added.");

        locations.MapPost("/", async Task<Created<LocationInfo>> (AddLocationRequest request, INaqel naqel, HttpContext context, CancellationToken cancellationToken) =>
        {
            var location = await naqel.Locations.AddAsync(request, cancellationToken).ConfigureAwait(false);
            return TypedResults.Created($"{context.Request.PathBase}/api/{NaqelServer.ApiVersion}/locations/{Uri.EscapeDataString(location.Name)}", location);
        }).WithName("AddLocation").WithSummary("Adds a storage location.");

        locations.MapPut("/{name}", (string name, UpdateLocationRequest request, INaqel naqel, CancellationToken cancellationToken) =>
            naqel.Locations.UpdateAsync(name, request, cancellationToken))
            .WithName("UpdateLocation").WithSummary("Changes a storage location's settings and what happens when a file is already there; a secret not given keeps its value.");

        locations.MapPost("/{name}/test", (string name, INaqel naqel, CancellationToken cancellationToken) =>
            naqel.Locations.TestAsync(name, cancellationToken))
            .WithName("TestLocation").WithSummary("Tries a location as it's kept: lists its folder, and writes a file there and deletes it again where its storage can delete.");

        locations.MapPost("/test", (TestLocationRequest request, INaqel naqel, CancellationToken cancellationToken) =>
            naqel.Locations.TestSettingsAsync(request, cancellationToken))
            .WithName("TestLocationSettings").WithSummary("Tries a location's settings before they're kept, as a kept one is tried; a secret not given is that of the location named, if one is.");

        locations.MapGet("/{name}/details", (string name, INaqel naqel, CancellationToken cancellationToken) =>
            naqel.Locations.GetDetailsAsync(name, cancellationToken))
            .WithName("GetLocationDetails").WithSummary("Where a location really is, its path and the disk, share or server that holds it, and how much room it has, as its storage said it within the last five minutes; nothing where it can't say.");

        locations.MapPost("/{name}/use-without-mount", (string name, INaqel naqel, CancellationToken cancellationToken) =>
            naqel.Locations.UseWithoutMountAsync(name, cancellationToken))
            .WithName("UseLocationWithoutMount").WithSummary("Goes on with a location's folder as it is, though the share or the disk it was on isn't there; the transfers that waited for that go on.");

        locations.MapDelete("/{name}", (string name, INaqel naqel, CancellationToken cancellationToken) =>
            Endpoints.Done(naqel.Locations.RemoveAsync(name, cancellationToken)))
            .WithName("RemoveLocation").WithSummary("Removes a storage location; transfers that save to it fail when they next need it.");

        locations.MapGet("/{name}/items", (string name, INaqel naqel, CancellationToken cancellationToken, string path = "") =>
            naqel.Locations.BrowseAsync(name, path, cancellationToken))
            .WithName("BrowseLocation").WithSummary("What's in a folder of a location, folders first, then files, each by name; the root unless a path is given.");

        locations.MapPost("/{name}/folders", (string name, CreateFolderRequest request, INaqel naqel, CancellationToken cancellationToken) =>
            naqel.Locations.CreateFolderAsync(name, request.Path, cancellationToken))
            .WithName("CreateLocationFolder").WithSummary("Makes an empty folder in a location, with the folders on the way.");

        locations.MapPost("/{name}/items/move", (string name, MoveItemRequest request, INaqel naqel, CancellationToken cancellationToken) =>
            naqel.Locations.MoveAsync(name, request, cancellationToken))
            .WithName("MoveLocationItem").WithSummary("Moves or renames a file or folder within a location; completed transfers still find their files, and one that isn't completed has it refused.");

        locations.MapPost("/{name}/items/trash", (string name, TrashItemRequest request, INaqel naqel, CancellationToken cancellationToken) =>
            naqel.Locations.TrashAsync(name, request.Path, cancellationToken))
            .WithName("TrashLocationItem").WithSummary("Deletes a file or folder of a location by moving it to the location's trash.");

        locations.MapGet("/{name}/trash", (string name, INaqel naqel, CancellationToken cancellationToken) =>
            naqel.Locations.ListTrashAsync(name, cancellationToken))
            .WithName("ListLocationTrash").WithSummary("What's in a location's trash, the latest first.");

        locations.MapPost("/{name}/trash/{trashedId}/restore", (string name, string trashedId, INaqel naqel, CancellationToken cancellationToken) =>
            naqel.Locations.RestoreAsync(name, trashedId, cancellationToken))
            .WithName("RestoreLocationItem").WithSummary("Moves something in a location's trash back to where it was.");

        locations.MapDelete("/{name}/trash/{trashedId}", (string name, string trashedId, INaqel naqel, CancellationToken cancellationToken) =>
            Endpoints.Done(naqel.Locations.DeleteTrashedAsync(name, trashedId, cancellationToken)))
            .WithName("DeleteTrashedItem").WithSummary("Deletes something in a location's trash for good.");

        locations.MapDelete("/{name}/trash", (string name, INaqel naqel, CancellationToken cancellationToken) =>
            Endpoints.Done(naqel.Locations.EmptyTrashAsync(name, cancellationToken)))
            .WithName("EmptyLocationTrash").WithSummary("Deletes everything in a location's trash for good.");

        locations.MapGet("/{name}/content", ReadAsync)
            .Produces<Stream>(StatusCodes.Status200OK, "application/octet-stream", "application/zip")
            .Produces<Stream>(StatusCodes.Status206PartialContent, "application/octet-stream", "application/zip")
            .WithName("ReadLocationContent").WithSummary("The content of a file of a location, or of a folder as a ZIP file; all of the location unless a path is given. It can be read in ranges, and goes on after a break with If-Range and the ETag.");
        locations.MapMethods("/{name}/content", [HttpMethods.Head], ReadAsync).ExcludeFromDescription();

        locations.MapPost("/{name}/archives", async Task<Created<LocationArchive>> (string name, CreateArchiveRequest request, INaqel naqel, HttpContext context, CancellationToken cancellationToken) =>
        {
            var archive = await naqel.Locations.CreateArchiveAsync(name, request, cancellationToken).ConfigureAwait(false);
            return TypedResults.Created($"{context.Request.PathBase}/api/{NaqelServer.ApiVersion}/locations/{Uri.EscapeDataString(name)}/archives/{archive.Id}/content", archive);
        }).WithName("CreateLocationArchive").WithSummary("Puts several files and folders of a location together, to be read as one ZIP file, which is made as it's read. It's forgotten once nobody has read it for a week.");

        locations.MapGet("/{name}/archives/{archiveId}/content", ReadArchiveAsync)
            .Produces<Stream>(StatusCodes.Status200OK, "application/zip")
            .Produces<Stream>(StatusCodes.Status206PartialContent, "application/zip")
            .WithName("ReadLocationArchive").WithSummary("The content of an archive, a ZIP file, which can be read as a folder's.");
        locations.MapMethods("/{name}/archives/{archiveId}/content", [HttpMethods.Head], ReadArchiveAsync).ExcludeFromDescription();

        locations.MapPost("/{name}/uploads", async Task<Created<LocationUpload>> (string name, CreateUploadRequest request, INaqel naqel, HttpContext context, CancellationToken cancellationToken) =>
        {
            var upload = await naqel.Locations.CreateUploadAsync(name, request, cancellationToken).ConfigureAwait(false);
            return TypedResults.Created($"{context.Request.PathBase}/api/{NaqelServer.ApiVersion}/locations/{Uri.EscapeDataString(name)}/uploads/{upload.Id}", upload);
        }).WithName("CreateLocationUpload").WithSummary("Begins writing a file in a location, whose folders are made for it. It gets its name once it's completed, and is canceled after a day nobody wrote to it.");

        locations.MapGet("/{name}/uploads/{uploadId}", (string name, string uploadId, INaqel naqel, CancellationToken cancellationToken) =>
            naqel.Locations.GetUploadAsync(name, uploadId, cancellationToken))
            .WithName("GetLocationUpload").WithSummary("How far an upload is, such as to go on after a break with what's missing.");

        locations.MapPut("/{name}/uploads/{uploadId}", async (string name, string uploadId, long offset, Stream content, INaqel naqel, HttpContext context, IHostApplicationLifetime lifetime, CancellationToken cancellationToken) =>
        {
            using var stopping = EndAsItStops(context, lifetime);
            return await naqel.Locations.WriteUploadAsync(name, uploadId, offset, content, cancellationToken).ConfigureAwait(false);
        })
            // Whatever type a client says it is, such as curl, which always says one
            .Accepts<Stream>("application/octet-stream", "*/*").WithMetadata(new DisableRequestSizeLimitAttribute())
            .WithName("WriteLocationUpload").WithSummary("Writes a part of an upload's content, of any size. What arrived before it broke off is kept.");

        locations.MapPost("/{name}/uploads/{uploadId}/complete", (string name, string uploadId, INaqel naqel, CancellationToken cancellationToken) =>
            naqel.Locations.CompleteUploadAsync(name, uploadId, cancellationToken))
            .WithName("CompleteLocationUpload").WithSummary("Gives an upload's file its name, once all of its content is written.");

        locations.MapDelete("/{name}/uploads/{uploadId}", (string name, string uploadId, INaqel naqel, CancellationToken cancellationToken) =>
            Endpoints.Done(naqel.Locations.CancelUploadAsync(name, uploadId, cancellationToken)))
            .WithName("CancelLocationUpload").WithSummary("Cancels an upload and deletes what was written of it.");
    }

    // Content can take hours, which the server doesn't wait for as it stops: whoever reads or sends it goes on once it's
    // back, as after any connection that broke
    private static CancellationTokenRegistration EndAsItStops(HttpContext context, IHostApplicationLifetime lifetime) => lifetime.ApplicationStopping.Register(context.Abort);

    private static async Task<FileStreamHttpResult> ReadAsync(string name, INaqel naqel, HttpContext context, IHostApplicationLifetime lifetime, CancellationToken cancellationToken, string path = "") =>
        Send(await naqel.Locations.OpenReadAsync(name, path, cancellationToken).ConfigureAwait(false), context, lifetime);

    private static async Task<FileStreamHttpResult> ReadArchiveAsync(string name, string archiveId, INaqel naqel, HttpContext context, IHostApplicationLifetime lifetime, CancellationToken cancellationToken) =>
        Send(await naqel.Locations.OpenArchiveAsync(name, archiveId, cancellationToken).ConfigureAwait(false), context, lifetime);

    private static FileStreamHttpResult Send(LocationContent content, HttpContext context, IHostApplicationLifetime lifetime)
    {
        context.Response.RegisterForDisposeAsync(content);
        context.Response.RegisterForDispose(EndAsItStops(context, lifetime));
        // It's anyone's file, which a browser is only to save, and to ask about again each time
        context.Response.Headers.XContentTypeOptions = "nosniff";
        context.Response.Headers.CacheControl = "private, no-cache";
        if (!content.Content.CanSeek)
        {
            context.Response.ContentLength = content.Length;
        }
        return TypedResults.Stream(content.Content, content.ContentType, content.Name, content.Modified,
            content.Version == null ? null : new EntityTagHeaderValue($"\"{content.Version}\""), enableRangeProcessing: content.Content.CanSeek);
    }
}
