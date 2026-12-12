using Naqel.Contracts;
using Naqel.Manager;
using Naqel.Plugins;

namespace Naqel.Application;

internal sealed class InteractionOperations(NaqelApp app) : IInteractionOperations
{
    public Task<IReadOnlyList<InteractionInfo>> ListAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<InteractionInfo>>([.. app.Manager.Interactions.Pending.Select(app.InteractionInfoOf)]);

    public Task AnswerAsync(string interactionId, InteractionAnswer answer, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(answer);
        return app.Manager.Interactions.Answer(interactionId, answer)
            ? Task.CompletedTask
            : Task.FromException(Errors.NotFound("questions.notWaiting", ("id", interactionId)));
    }
}
