using Microsoft.AspNetCore.Http.HttpResults;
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

        locations.MapDelete("/{name}", (string name, INaqel naqel, CancellationToken cancellationToken) =>
            Endpoints.Done(naqel.Locations.RemoveAsync(name, cancellationToken)))
            .WithName("RemoveLocation").WithSummary("Removes a storage location; jobs that save to it fail when they next need it.");

        locations.MapGet("/{name}/items", (string name, INaqel naqel, CancellationToken cancellationToken, string path = "") =>
            naqel.Locations.BrowseAsync(name, path, cancellationToken))
            .WithName("BrowseLocation").WithSummary("What's in a folder of a location, folders first, then files, each by name; the root unless a path is given.");
    }
}
