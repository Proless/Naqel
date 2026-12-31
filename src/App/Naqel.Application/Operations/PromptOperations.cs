using Naqel.Contracts;
using Naqel.Manager;
using Naqel.Plugins;

namespace Naqel.Application;

internal sealed class PromptOperations(NaqelApp app) : IPromptOperations
{
    public Task<IReadOnlyList<PromptInfo>> ListAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<PromptInfo>>([.. app.Manager.Prompts.Pending.Select(ToInfo)]);

    public Task RespondAsync(string promptId, PromptResponse response, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(response);
        // A response is one of its buttons, or none, declining it
        if (response.Action is { } action && app.Manager.Prompts.Pending.FirstOrDefault(pending => pending.Id == promptId) is { } prompt
            && !prompt.Request.Responses.Any(button => button.Key == action))
        {
            return Task.FromException(Errors.Invalid("prompts.noButton", ("id", promptId), ("button", action)));
        }
        return app.Manager.Prompts.Respond(promptId, response)
            ? Task.CompletedTask
            : Task.FromException(Errors.NotFound("prompts.notWaiting", ("id", promptId)));
    }

    // A prompt with the plugin it's from, as far as Naqel knows it: a transfer's, its resolver's; one while signing in, the
    // service's
    internal PromptInfo ToInfo(PendingPrompt pending) => new(pending.Id, pending.Request, pending.Opened)
    {
        PluginId = pending.Request.TransferId is { } transferId
            ? app.Manager.Find(transferId) is { } transfer ? app.PluginIdOf(transfer.Resolver) : null
            : pending.Service is { } service ? app.PluginIdOf(registrations => registrations.AccountProviders.Any(provider => provider.Service == service)) : null
    };
}
