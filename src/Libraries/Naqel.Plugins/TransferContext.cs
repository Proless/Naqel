namespace Naqel.Plugins;

/// <summary>
/// The transfer a resolution is for, which Naqel's engine puts into the <see cref="ResolveContext"/> it resolves with, so a
/// resolver can ask the user about that transfer: <c>context.Get&lt;TransferContext&gt;()</c>. There's none while a link is only
/// shown, before a transfer is added for it; a resolver that would have to ask then fails, saying what it needs.
/// </summary>
/// <param name="TransferId">The manager's id for the transfer</param>
/// <param name="Prompt">Prompts the user; the transfer awaits the response until the user gives it</param>
public sealed record TransferContext(string TransferId, IUserPrompt Prompt);
