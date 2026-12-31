namespace Naqel.Plugins;

/// <summary>
/// Prompts the user for something, instead of failing, such as a password for a protected link or which quality to
/// download. The desktop app shows the prompt right away; the server keeps it until the user responds in a UI or through
/// its API.
/// </summary>
/// <remarks>
/// A prompt may stay open for a long time, and the response may never come before the transfer is removed or Naqel stops,
/// which cancels the wait. Plugins never solve captchas themselves; they prompt the user.
/// </remarks>
public interface IUserPrompt
{
    /// <summary>
    /// Prompts the user, and waits for the response.
    /// </summary>
    /// <returns>The response, which may be that the user declined</returns>
    /// <exception cref="ArgumentException">It has no key, or no button to respond with</exception>
    Task<PromptResponse> PromptAsync(PromptRequest request, CancellationToken cancellationToken);
}
