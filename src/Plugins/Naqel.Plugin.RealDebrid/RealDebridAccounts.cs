using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json;
using Naqel.Plugins;

namespace Naqel.Plugin.RealDebrid;

/// <summary>
/// Signs in to Real-Debrid the way it has for open-source apps: it gives a code, which the user allows on its page in any
/// browser, also on another device, and then an app of the account's own, so Naqel ships no secret and never sees the
/// password.
/// </summary>
[SuppressMessage("Design", "CA1001", Justification = "The lock never creates a wait handle, so it holds nothing to release")]
internal sealed class RealDebridAccounts(HttpClient client, Hosters hosters, Texts texts, TimeProvider time) : IAccountProvider
{
    // Real-Debrid's own, for every open-source app
    private const string OpenSourceClientId = "X245A4XAIBGVM";
    private const string DeviceGrant = "http://oauth.net/grant_type/device/1.0";
    private static readonly Uri Address = new("https://api.real-debrid.com/oauth/v2/");

    private const string ClientIdKey = "clientId";
    private const string ClientSecretKey = "clientSecret";
    private const string RefreshTokenKey = "refreshToken";
    private const string AccessTokenKey = "accessToken";
    private const string ExpiresKey = "expires";

    private readonly SemaphoreSlim _refreshing = new(1, 1);

    /// <inheritdoc />
    public string Service => RealDebridApi.Service;

    /// <inheritdoc />
    public string Title => "Real-Debrid";

    /// <inheritdoc />
    public async Task<AccountInfo> SignInAsync(Uri? reference, IInteraction interaction, Func<string, IAccountSecrets> secrets, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(interaction);
        ArgumentNullException.ThrowIfNull(secrets);
        var device = await GetAsync($"device/code?client_id={OpenSourceClientId}&new_credentials=yes", cancellationToken).ConfigureAwait(false);
        if (RealDebridApi.TextOf(device, "device_code") is not { } deviceCode || RealDebridApi.TextOf(device, "user_code") is not { } userCode)
        {
            throw Refused(device);
        }
        var page = new Uri(RealDebridApi.TextOf(device, "direct_verification_url") ?? RealDebridApi.TextOf(device, "verification_url") ?? "https://real-debrid.com/device");
        var every = TimeSpan.FromSeconds(Math.Max(1, RealDebridApi.NumberOf(device, "interval") ?? 5));
        var until = time.GetUtcNow() + TimeSpan.FromSeconds(RealDebridApi.NumberOf(device, "expires_in") ?? 900);

        var app = await AllowedAsync(interaction, page, userCode, deviceCode, every, until, cancellationToken).ConfigureAwait(false);
        var tokens = await TokensAsync(app.Id, app.Secret, deviceCode, cancellationToken).ConfigureAwait(false);

        // Whose it is, which the account is kept as
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(RealDebridApi.Address, "user"));
        request.Headers.Authorization = new("Bearer", tokens.Access);
        var user = await AskAsync(request, cancellationToken).ConfigureAwait(false);
        var id = RealDebridApi.NumberOf(user, "id")?.ToString(CultureInfo.InvariantCulture) ?? throw Refused(user);
        var kept = secrets(id);
        await kept.SetAsync(ClientIdKey, app.Id, cancellationToken).ConfigureAwait(false);
        await kept.SetAsync(ClientSecretKey, app.Secret, cancellationToken).ConfigureAwait(false);
        await KeepAsync(kept, tokens, cancellationToken).ConfigureAwait(false);
        await KnowHostersAsync(cancellationToken).ConfigureAwait(false);
        return new AccountInfo(Service, id, RealDebridApi.TextOf(user, "username") ?? id);
    }

    /// <inheritdoc />
    public async Task<string> GetTokenAsync(AccountInfo account, IAccountSecrets secrets, bool refresh, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(secrets);
        var rejected = refresh ? await secrets.GetAsync(AccessTokenKey, cancellationToken).ConfigureAwait(false) : null;
        await _refreshing.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            // One that asked at the same time may have a fresh one already
            var current = await secrets.GetAsync(AccessTokenKey, cancellationToken).ConfigureAwait(false);
            var expires = DateTimeOffset.TryParse(await secrets.GetAsync(ExpiresKey, cancellationToken).ConfigureAwait(false), CultureInfo.InvariantCulture, out var when) ? when : DateTimeOffset.MinValue;
            if (current != null && current != rejected && time.GetUtcNow() < expires)
            {
                return current;
            }
            if (await secrets.GetAsync(ClientIdKey, cancellationToken).ConfigureAwait(false) is not { } clientId
                || await secrets.GetAsync(ClientSecretKey, cancellationToken).ConfigureAwait(false) is not { } clientSecret
                || await secrets.GetAsync(RefreshTokenKey, cancellationToken).ConfigureAwait(false) is not { } refreshToken)
            {
                throw new TransferException(texts.Of("signInAgain"), TransferErrorKind.Unauthorized, side: TransferSide.Source);
            }
            var tokens = await TokensAsync(clientId, clientSecret, refreshToken, cancellationToken).ConfigureAwait(false);
            await KeepAsync(secrets, tokens, cancellationToken).ConfigureAwait(false);
            return tokens.Access;
        }
        finally
        {
            _refreshing.Release();
        }
    }

    /// <inheritdoc />
    public async Task SignOutAsync(AccountInfo account, IAccountSecrets secrets, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(secrets);
        if (await secrets.GetAsync(AccessTokenKey, cancellationToken).ConfigureAwait(false) is not { } token)
        {
            return;
        }
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(RealDebridApi.Address, "disable_access_token"));
            request.Headers.Authorization = new("Bearer", token);
            using var response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            // It's forgotten here all the same, and ends by itself there
            Trace.TraceWarning($"Real-Debrid couldn't be told of signing out: {ex.Message}");
        }
    }

    // Shows the code and the page to allow it on, and asks Real-Debrid every few seconds whether the user did; the question
    // goes once they have, and its button asks at once
    private async Task<(string Id, string Secret)> AllowedAsync(IInteraction interaction, Uri page, string userCode, string deviceCode, TimeSpan every, DateTimeOffset until, CancellationToken cancellationToken)
    {
        var notYet = false;
        while (true)
        {
            using var asking = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var question = interaction.AskAsync(QuestionOf(page, userCode, notYet), asking.Token);
            try
            {
                while (!question.IsCompleted)
                {
                    await Task.WhenAny(question, Task.Delay(every, time, asking.Token)).ConfigureAwait(false);
                    cancellationToken.ThrowIfCancellationRequested();
                    if (question.IsCompletedSuccessfully && question.Result.IsDeclined)
                    {
                        throw new TransferException(texts.Of("signInCanceled"), TransferErrorKind.Unauthorized);
                    }
                    var app = await GetAsync($"device/credentials?client_id={OpenSourceClientId}&code={Uri.EscapeDataString(deviceCode)}", cancellationToken).ConfigureAwait(false);
                    if (RealDebridApi.TextOf(app, "client_id") is { } id && RealDebridApi.TextOf(app, "client_secret") is { } secret)
                    {
                        return (id, secret);
                    }
                    if (time.GetUtcNow() >= until)
                    {
                        throw new TransferException(texts.Of("signInExpired"), TransferErrorKind.Expired);
                    }
                }
                await question.ConfigureAwait(false);
                notYet = true;
            }
            finally
            {
                await asking.CancelAsync().ConfigureAwait(false);
                await question.ContinueWith(_ => { }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default).ConfigureAwait(false);
            }
        }
    }

    private static InteractionRequest QuestionOf(Uri page, string userCode, bool notYet)
    {
        var code = new Dictionary<string, string> { ["code"] = userCode };
        List<ViewBlock> blocks =
        [
            new TextBlock($"Open Real-Debrid's page, sign in there if it asks, and allow the code {userCode}. This closes by itself then.") { Key = "questions.signIn.text", Arguments = code },
            new ActionsBlock(
            [
                new ViewAction("page", "Open the page") { Url = page, Kind = ActionKind.Primary },
                new ViewAction("check", "I've allowed it")
            ])
        ];
        if (notYet)
        {
            blocks.Insert(0, new NoticeBlock(NoticeTone.Warning, "Not allowed yet") { Text = "Real-Debrid doesn't have your answer yet.", Key = "questions.signIn.notYet" });
        }
        return new InteractionRequest("questions.signIn", "Sign in to Real-Debrid", new PluginView { Blocks = blocks });
    }

    // For the code of a device or a refresh token alike, as Real-Debrid has it
    private async Task<Tokens> TokensAsync(string clientId, string clientSecret, string code, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(Address, "token"))
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["client_id"] = clientId,
                ["client_secret"] = clientSecret,
                ["code"] = code,
                ["grant_type"] = DeviceGrant
            })
        };
        var answer = await AskAsync(request, cancellationToken).ConfigureAwait(false);
        return RealDebridApi.TextOf(answer, "access_token") is { } access && RealDebridApi.TextOf(answer, "refresh_token") is { } refresh
            ? new Tokens(access, refresh, TimeSpan.FromSeconds(RealDebridApi.NumberOf(answer, "expires_in") ?? 3600))
            : throw new TransferException(texts.Of("signInAgain"), TransferErrorKind.Unauthorized, side: TransferSide.Source);
    }

    private async Task KeepAsync(IAccountSecrets secrets, Tokens tokens, CancellationToken cancellationToken)
    {
        await secrets.SetAsync(RefreshTokenKey, tokens.Refresh, cancellationToken).ConfigureAwait(false);
        await secrets.SetAsync(AccessTokenKey, tokens.Access, cancellationToken).ConfigureAwait(false);
        // Renewed a little before it ends, rather than refused in the middle of something
        await secrets.SetAsync(ExpiresKey, (time.GetUtcNow() + tokens.Lasts - TimeSpan.FromMinutes(5)).ToString("O", CultureInfo.InvariantCulture), cancellationToken).ConfigureAwait(false);
    }

    // So the first link after signing in is taken at once; without it, the list is fetched with that link
    private async Task KnowHostersAsync(CancellationToken cancellationToken)
    {
        try
        {
            await hosters.RefreshAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or IOException)
        {
            Trace.TraceWarning($"Real-Debrid's list of file hosts couldn't be fetched: {ex.Message}");
        }
    }

    private async Task<JsonElement> GetAsync(string path, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(Address, path));
        return await AskAsync(request, cancellationToken).ConfigureAwait(false);
    }

    // The answer whatever its status, as Real-Debrid says with one that the user hasn't allowed the code yet
    private async Task<JsonElement> AskAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        using var response = await RealDebridApi.SendAsync(client, request, texts, cancellationToken).ConfigureAwait(false);
        return await RealDebridApi.ReadAsync(response, cancellationToken).ConfigureAwait(false) ?? default;
    }

    private TransferException Refused(JsonElement answer) =>
        new(texts.Of("refused", ("reason", RealDebridApi.TextOf(answer, "error") ?? "?")), TransferErrorKind.Unauthorized, side: TransferSide.Source);

    private sealed record Tokens(string Access, string Refresh, TimeSpan Lasts);
}
