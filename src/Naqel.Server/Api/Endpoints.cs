using Microsoft.AspNetCore.Http.HttpResults;

namespace Naqel.Server.Api;

internal static class Endpoints
{
    /// <summary>An operation that returns nothing, answered with 204 No Content once it's done.</summary>
    public static async Task<NoContent> Done(Task operation)
    {
        await operation.ConfigureAwait(false);
        return TypedResults.NoContent();
    }
}
