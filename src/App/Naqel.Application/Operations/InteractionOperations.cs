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
        // An answer is one of its buttons, or none, declining it
        if (answer.Action is { } action && app.Manager.Interactions.Pending.FirstOrDefault(pending => pending.Id == interactionId) is { } question
            && !question.Request.Answers.Any(button => button.Key == action))
        {
            return Task.FromException(Errors.Invalid("questions.noButton", ("id", interactionId), ("button", action)));
        }
        return app.Manager.Interactions.Answer(interactionId, answer)
            ? Task.CompletedTask
            : Task.FromException(Errors.NotFound("questions.notWaiting", ("id", interactionId)));
    }
}
