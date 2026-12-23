using Naqel.Plugins;
using static Naqel.Plugin.RealDebrid.Tests.RealDebridRun;

namespace Naqel.Plugin.RealDebrid.Tests;

/// <summary>
/// Signing in to Real-Debrid with a code, and keeping the account's token good.
/// </summary>
public sealed class RealDebridAccountTests
{
    private static async Task<Naqel.Manager.PendingInteraction> AskedAsync(RealDebridRun run)
    {
        await UntilAsync(() => run.Manager.Interactions.Pending.Count == 1, "the question was asked");
        return run.Manager.Interactions.Pending[0];
    }

    [Fact]
    public async Task Signing_in_shows_a_code_and_ends_by_itself_once_its_allowed()
    {
        await using var run = await StartAsync();
        var signingIn = run.Manager.Accounts.SignInAsync("real-debrid", cancellationToken: Token);

        var view = (await AskedAsync(run)).Request.View;
        var text = Assert.Single(view.Blocks.OfType<TextBlock>());
        Assert.Contains("ABCD1234", text.Text, StringComparison.Ordinal);
        Assert.Equal("ABCD1234", text.Arguments["code"]);
        var page = Assert.Single(view.Blocks.OfType<ActionsBlock>()).Actions[0];
        Assert.Equal("https://real-debrid.com/authorize?client_id=X245A4XAIBGVM&device_id=DEVICE", page.Url!.AbsoluteUri);

        // It isn't asked more often than it says, and goes on while the user hasn't answered there
        run.Time.Advance(TimeSpan.FromSeconds(4));
        Assert.Equal(0, run.Service.CountOf("oauth/device/credentials"));
        run.Time.Advance(TimeSpan.FromSeconds(1));
        await UntilAsync(() => run.Service.CountOf("oauth/device/credentials") == 1, "it was asked");
        Assert.False(signingIn.IsCompleted);

        run.Service.Allowed = true;
        await run.AdvanceUntilAsync(() => signingIn.IsCompleted, "signed in");
        var account = await signingIn;
        Assert.Equal(new AccountInfo("real-debrid", "5", "alice"), account);
        Assert.Empty(run.Manager.Interactions.Pending);
        Assert.Equal([account], run.Manager.Accounts.All);
    }

    [Fact]
    public async Task Saying_its_allowed_before_it_is_asks_again_and_declining_ends_it()
    {
        await using var run = await StartAsync();
        var signingIn = run.Manager.Accounts.SignInAsync("real-debrid", cancellationToken: Token);
        var first = await AskedAsync(run);

        Assert.True(run.Manager.Interactions.Answer(first.Id, new InteractionAnswer("check")));
        await UntilAsync(() => run.Manager.Interactions.Pending is [var next] && next.Id != first.Id, "it asked again");
        var second = run.Manager.Interactions.Pending[0];
        Assert.IsType<NoticeBlock>(second.Request.View.Blocks[0]);
        Assert.Equal(1, run.Service.CountOf("oauth/device/credentials"));

        run.Manager.Interactions.Answer(second.Id, InteractionAnswer.Declined);
        var canceled = await Assert.ThrowsAsync<TransferException>(() => signingIn);
        Assert.Equal((TransferErrorKind.Unauthorized, "Signing in to Real-Debrid was canceled"), (canceled.Kind, canceled.Message));
        Assert.Empty(run.Manager.Accounts.All);
    }

    [Fact]
    public async Task A_code_nobody_allows_expires()
    {
        await using var run = await StartAsync();
        var signingIn = run.Manager.Accounts.SignInAsync("real-debrid", cancellationToken: Token);
        await AskedAsync(run);

        await UntilAsync(() =>
        {
            run.Time.Advance(TimeSpan.FromSeconds(100));
            return signingIn.IsCompleted;
        }, "it gave up");

        Assert.Equal(TransferErrorKind.Expired, (await Assert.ThrowsAsync<TransferException>(() => signingIn)).Kind);
        Assert.Empty(run.Manager.Interactions.Pending);
    }

    [Fact]
    public async Task A_token_is_renewed_before_it_ends_and_when_its_refused()
    {
        await using var run = await StartAsync("alice");
        Task<string> TokenAsync() => run.Manager.Accounts.GetTokenAsync("real-debrid", "5", refresh: false, Token);
        var first = await TokenAsync();
        Assert.Equal(first, await TokenAsync());

        run.Time.Advance(TimeSpan.FromMinutes(56));
        var second = await TokenAsync();
        Assert.NotEqual(first, second);

        // One that's refused in the middle of things is replaced without anyone noticing, once for all the links asked of
        run.Service.Tokens.Clear();
        var links = Enumerable.Range(0, 20).Select(n => $"https://hoster.test/{n}").ToArray();
        Array.ForEach(links, link => run.Service.Files[link] = (link[^1] + ".bin", Content(10)));
        run.Service.Folders["https://hoster.test/folder/many"] = links;
        var renewals = run.Service.CountOf("oauth/token");
        Assert.Equal(20, Assert.Single((await run.InspectAsync("https://hoster.test/folder/many"))!.Facts, fact => fact.Key == "files").Number);
        Assert.Equal(renewals + 1, run.Service.CountOf("oauth/token"));
        Assert.Equal($"refresh-{second}", run.Service.Asked.Last(asked => asked.Path == "oauth/token").Form["code"]);
    }

    [Fact]
    public async Task Signing_out_ends_the_token_there_and_the_links_are_no_longer_taken()
    {
        await using var run = await StartAsync("alice");
        Assert.True(Assert.Single(run.Plugin.SourceResolvers).CanResolve(new Uri("https://hoster.test/a")));

        await run.Manager.Accounts.SignOutAsync("real-debrid", "5", Token);

        Assert.Equal(1, run.Service.CountOf("disable_access_token"));
        Assert.Empty(run.Service.Tokens);
        Assert.False(run.Plugin.SourceResolvers[0].CanResolve(new Uri("https://hoster.test/a")));
    }

    [Fact]
    public async Task Checking_the_account_says_whose_it_is_and_until_when_its_premium()
    {
        await using var run = await StartAsync("alice");
        var day = new DateTime(2027, 3, 4).ToString("D", System.Globalization.CultureInfo.GetCultureInfo("en-GB"));
        Assert.Equal($"alice is premium until {day}", await run.CheckAccountAsync());

        await run.Manager.Accounts.SignOutAsync("real-debrid", "5", Token);
        Assert.Equal(TransferErrorKind.Unauthorized, (await Assert.ThrowsAsync<TransferException>(run.CheckAccountAsync)).Kind);
        await run.SignInAsync("free");
        Assert.Equal("free isn't premium, so Real-Debrid downloads only little for it", await run.CheckAccountAsync());
    }
}
