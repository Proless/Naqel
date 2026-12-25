using Naqel.Contracts;
using Naqel.Plugins;

namespace Naqel.Server.Api;

/// <summary>
/// <see cref="IPromptOperations"/> under <c>/prompts</c>.
/// </summary>
internal static class PromptEndpoints
{
    public static void MapPrompts(this IEndpointRouteBuilder api)
    {
        var prompts = api.MapGroup("/prompts").WithTags("Prompts");

        prompts.MapGet("/", (INaqel naqel, CancellationToken cancellationToken) => naqel.Prompts.ListAsync(cancellationToken))
            .WithName("ListPrompts").WithSummary("The open prompts, oldest first.");

        prompts.MapPost("/{promptId}/response", (string promptId, PromptResponse response, INaqel naqel, CancellationToken cancellationToken) =>
            Endpoints.Done(naqel.Prompts.RespondAsync(promptId, response, cancellationToken)))
            .WithName("RespondToPrompt").WithSummary("Responds to an open prompt with the button pressed and what's typed; a null action declines it.");
    }
}
