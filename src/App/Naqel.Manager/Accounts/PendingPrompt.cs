using Naqel.Plugins;

namespace Naqel.Manager;

/// <summary>
/// An open prompt, waiting for the user's response.
/// </summary>
/// <param name="Id">Its id, to respond to it with <see cref="Prompts.Respond"/></param>
/// <param name="Request">What the user is prompted for</param>
/// <param name="Opened">When it opened</param>
public sealed record PendingPrompt(string Id, PromptRequest Request, DateTimeOffset Opened)
{
    /// <summary>The service it's for while signing in, if it is.</summary>
    public string? Service { get; init; }
}
