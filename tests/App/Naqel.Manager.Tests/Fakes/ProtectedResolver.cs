using Naqel.Plugins;

namespace Naqel.Manager.Tests.Fakes;

/// <summary>
/// Resolves <c>protected:name</c> links, which need a password: it asks the user for it through the transfer's context, like
/// a file host's plugin for a protected link.
/// </summary>
public sealed class ProtectedResolver(string password) : ISourceResolver
{
    private int _asked;

    public Dictionary<string, byte[]> Files { get; } = new(StringComparer.Ordinal);

    public int Asked => Volatile.Read(ref _asked);

    /// <summary>The response that opens the link with <paramref name="typed"/>.</summary>
    public static PromptResponse Response(string typed) => new("open") { Values = new Dictionary<string, string> { ["password"] = typed } };

    public bool CanResolve(Uri reference) => reference.Scheme == "protected";

    public async IAsyncEnumerable<Resolved> ResolveAsync(Uri reference, ResolveContext context, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var transfer = context.Get<TransferContext>() ?? throw new InvalidOperationException("Resolved outside a transfer");
        Interlocked.Increment(ref _asked);
        var response = await transfer.Prompt.PromptAsync(new PromptRequest("prompts.password", "This link needs a password", new PluginView
        {
            Title = reference.AbsolutePath,
            Blocks =
            [
                new FieldsBlock([new SettingDefinition("password", "Password", SettingKind.Secret) { Required = true }]),
                new ActionsBlock([new ViewAction("open", "Open") { Kind = ActionKind.Primary }])
            ]
        }), cancellationToken);
        if (response.IsDeclined)
        {
            throw new TransferException("No password, no file", TransferErrorKind.AccessDenied, side: TransferSide.Source);
        }
        if (response.Values.GetValueOrDefault("password") != password)
        {
            throw new TransferException("Wrong password", TransferErrorKind.Unauthorized, side: TransferSide.Source);
        }
        var name = reference.AbsolutePath;
        var source = new SlowSource(Files[name], name, TimeSpan.Zero);
        yield return new ResolvedSource(source, "", await source.GetInfoAsync(cancellationToken));
    }
}
