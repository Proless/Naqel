using Naqel.Plugins;

namespace Naqel.Contracts;

/// <summary>
/// The questions plugins ask the user, such as a password for a protected link. A job with a question waiting needs
/// attention until it's answered.
/// </summary>
public interface IInteractionOperations
{
    /// <summary>
    /// The questions waiting for an answer, oldest first.
    /// </summary>
    Task<IReadOnlyList<InteractionInfo>> ListAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Answers a waiting question with one of its buttons and what's typed and chosen in its view, or declines it with
    /// <see cref="InteractionAnswer.Declined"/>.
    /// </summary>
    /// <exception cref="NaqelException">The question isn't waiting any more (<see cref="NaqelErrorCode.NotFound"/>), or
    /// has no such button (<see cref="NaqelErrorCode.InvalidArgument"/>)</exception>
    Task AnswerAsync(string interactionId, InteractionAnswer answer, CancellationToken cancellationToken = default);
}

/// <summary>
/// A question waiting for the user's answer.
/// </summary>
/// <param name="Id">Its id, for answering it</param>
/// <param name="Request">What's asked, and about which job</param>
/// <param name="Asked">When it was asked</param>
public sealed record InteractionInfo(string Id, InteractionRequest Request, DateTimeOffset Asked)
{
    /// <summary>
    /// The id of the plugin whose catalogs word it: for a question about a job, the plugin of the job's
    /// engine; for one while signing in, the plugin of the service. <c>null</c> where neither is known.
    /// </summary>
    public string? PluginId { get; init; }
}
