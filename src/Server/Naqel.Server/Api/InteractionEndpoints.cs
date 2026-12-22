using Naqel.Contracts;
using Naqel.Plugins;

namespace Naqel.Server.Api;

/// <summary>
/// <see cref="IInteractionOperations"/> under <c>/interactions</c>.
/// </summary>
internal static class InteractionEndpoints
{
    public static void MapInteractions(this IEndpointRouteBuilder api)
    {
        var interactions = api.MapGroup("/interactions").WithTags("Interactions");

        interactions.MapGet("/", (INaqel naqel, CancellationToken cancellationToken) => naqel.Interactions.ListAsync(cancellationToken))
            .WithName("ListInteractions").WithSummary("The questions waiting for an answer, oldest first.");

        interactions.MapPost("/{interactionId}/answer", (string interactionId, InteractionAnswer answer, INaqel naqel, CancellationToken cancellationToken) =>
            Endpoints.Done(naqel.Interactions.AnswerAsync(interactionId, answer, cancellationToken)))
            .WithName("AnswerInteraction").WithSummary("Answers a waiting question with the button pressed and what's typed; a null action declines it.");
    }
}
