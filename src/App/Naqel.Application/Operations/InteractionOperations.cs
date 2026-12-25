using Naqel.Contracts;
using Naqel.Manager;
using Naqel.Plugins;

namespace Naqel.Application;

internal sealed class InteractionOperations(NaqelApp app) : IInteractionOperations
{
    public Task<IReadOnlyList<InteractionInfo>> ListAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<InteractionInfo>>([.. app.Manager.Interactions.Pending.Select(ToInfo)]);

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

    // A question with the plugin it's from, as far as Naqel knows it: a job's, its resolver's; one while signing in, the
    // service's
    internal InteractionInfo ToInfo(PendingInteraction pending) => new(pending.Id, pending.Request, pending.Asked)
    {
        PluginId = pending.Request.JobId is { } jobId
            ? app.Manager.Find(jobId) is { } job ? app.PluginIdOf(job.Resolver) : null
            : pending.Service is { } service ? app.PluginIdOf(registrations => registrations.AccountProviders.Any(provider => provider.Service == service)) : null
    };
}
