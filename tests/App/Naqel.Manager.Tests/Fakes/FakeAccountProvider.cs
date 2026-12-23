using Naqel.Plugins;

namespace Naqel.Manager.Tests.Fakes;

/// <summary>
/// Signs in like an OAuth service: asks the user to open its sign-in page, takes the code the page hands back, and
/// keeps a refresh token that each refresh replaces.
/// </summary>
public sealed class FakeAccountProvider(string service = "cloud") : IAccountProvider
{
    private int _issued;

    public string Service { get; } = service;

    public string Title => "Cloud";

    public List<AccountInfo> SignedOut { get; } = [];

    /// <summary>The links it was to sign in for, <c>null</c> where for none.</summary>
    public List<Uri?> SignedInFor { get; } = [];

    /// <summary>The answer that signs in with the address the sign-in page ended on, with its <paramref name="code"/>.</summary>
    public static InteractionAnswer Answer(string code) => new("signIn") { Values = new Dictionary<string, string> { ["address"] = code } };

    public async Task<AccountInfo> SignInAsync(Uri? reference, IInteraction interaction, Func<string, IAccountSecrets> secrets, CancellationToken cancellationToken)
    {
        SignedInFor.Add(reference);
        // Its page to open, and what it ended on to paste
        var answer = await interaction.AskAsync(new InteractionRequest("questions.signIn", "Sign in to Cloud", new PluginView
        {
            Blocks =
            [
                new TextBlock("Sign in on Cloud's page, then paste the address it ends on here."),
                new FieldsBlock([new SettingDefinition("address", "Address", SettingKind.Text) { Required = true }]),
                new ActionsBlock(
                [
                    new ViewAction("page", "Open the page") { Url = new Uri("https://cloud.test/authorize") },
                    new ViewAction("signIn", "Sign in") { Kind = ActionKind.Primary }
                ])
            ]
        }), cancellationToken);
        if (answer.Action != "signIn" || answer.Values.GetValueOrDefault("address") is not { } code || !code.StartsWith("code-", StringComparison.Ordinal))
        {
            throw new TransferException("Signing in was canceled", TransferErrorKind.Unauthorized);
        }
        var account = new AccountInfo(Service, code["code-".Length..], $"{code["code-".Length..]}@cloud.test");
        await secrets(account.Id).SetAsync("refresh", "refresh-0", cancellationToken);
        return account;
    }

    public async Task<string> GetTokenAsync(AccountInfo account, IAccountSecrets secrets, bool refresh, CancellationToken cancellationToken)
    {
        var current = await secrets.GetAsync("refresh", cancellationToken)
            ?? throw new TransferException("Sign in again", TransferErrorKind.Unauthorized);
        if (refresh)
        {
            current = $"refresh-{Interlocked.Increment(ref _issued)}";
            await secrets.SetAsync("refresh", current, cancellationToken);
        }
        return $"token-for-{account.Id}-{current}";
    }

    public Task SignOutAsync(AccountInfo account, IAccountSecrets secrets, CancellationToken cancellationToken)
    {
        SignedOut.Add(account);
        return Task.CompletedTask;
    }
}
