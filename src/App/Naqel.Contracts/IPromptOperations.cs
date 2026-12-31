using Naqel.Plugins;

namespace Naqel.Contracts;

/// <summary>
/// The prompts plugins show the user, such as for a password a protected link needs. A transfer with an open prompt awaits
/// the response until the user gives it.
/// </summary>
public interface IPromptOperations
{
    /// <summary>
    /// The open prompts, oldest first.
    /// </summary>
    Task<IReadOnlyList<PromptInfo>> ListAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Responds to an open prompt with one of its buttons and what's typed and chosen in its view, or declines it with
    /// <see cref="PromptResponse.Declined"/>.
    /// </summary>
    /// <exception cref="NaqelException">The prompt isn't open anymore (<see cref="NaqelErrorCode.NotFound"/>), or
    /// has no such button (<see cref="NaqelErrorCode.InvalidArgument"/>)</exception>
    Task RespondAsync(string promptId, PromptResponse response, CancellationToken cancellationToken = default);
}

/// <summary>
/// An open prompt, waiting for the user's response.
/// </summary>
/// <param name="Id">Its id, for responding to it</param>
/// <param name="Request">What's asked, and about which transfer</param>
/// <param name="Opened">When it opened</param>
public sealed record PromptInfo(string Id, PromptRequest Request, DateTimeOffset Opened)
{
    /// <summary>
    /// The id of the plugin whose catalogs word it: for a prompt about a transfer, the plugin of the transfer's
    /// engine; for one while signing in, the plugin of the service. <c>null</c> where neither is known.
    /// </summary>
    public string? PluginId { get; init; }
}
