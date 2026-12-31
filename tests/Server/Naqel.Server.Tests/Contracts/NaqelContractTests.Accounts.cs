using System.Net;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Naqel.Application;
using Naqel.Application.Tests.Fakes;
using Naqel.Client;
using Naqel.Contracts;
using Naqel.Files;
using Naqel.Manager.Tests.Fakes;
using Naqel.Plugins;
using Naqel.Storage;

namespace Naqel.Server.Tests;

// The contracts: prompts, and accounts signed in to
public sealed partial class NaqelContractTests
{
    [Fact]
    public async Task A_plugins_prompt_is_listed_and_responded_to_through_the_contracts()
    {
        var protectedFiles = new ProtectedResolver("open sesame");
        protectedFiles.Files["secret.bin"] = [1, 2, 3];
        var naqel = await StartAsync(builtIns: new BuiltInPlugin("test.protected", registry => registry.AddResolver(new TransferResolver { Sources = protectedFiles })));
        await using var events = new EventRecorder(naqel);
        await FolderAsync(naqel, "downloads", Downloads);

        var transfer = await naqel.Transfers.AddAsync(new AddTransferRequest(new Uri("protected:secret.bin")) { Destination = ToDownloads }, Token);

        var opened = await events.WaitForAsync<PromptOpened>(e => e.Prompt.Request.TransferId == transfer.Id, "the prompt opened");
        // Its view, with a field for the password and a button to respond with
        var view = opened.Prompt.Request.View;
        Assert.Equal(("prompts.password", "secret.bin"), (opened.Prompt.Request.Key, view.Title));
        Assert.Equal(SettingKind.Secret, Assert.Single(Assert.IsType<FieldsBlock>(view.Blocks[0]).Fields).Kind);
        Assert.Equal([opened.Prompt.Id], (await naqel.Prompts.ListAsync(Token)).Select(prompt => prompt.Id));
        await Eventually.Async(() => naqel.Transfers.GetAsync(transfer.Id, Token).Result.State == TransferStatus.AwaitingResponse, "the transfer awaits the response");

        // Only a button it has is a response
        var wrong = await Assert.ThrowsAsync<NaqelException>(() => naqel.Prompts.RespondAsync(opened.Prompt.Id, new PromptResponse("close"), Token));
        Assert.Equal((NaqelErrorCode.InvalidArgument, "prompts.noButton"), (wrong.Code, wrong.Key));
        Assert.Single(await naqel.Prompts.ListAsync(Token));
        await naqel.Prompts.RespondAsync(opened.Prompt.Id, ProtectedResolver.Response("open sesame"), Token);

        await events.WaitForAsync<PromptClosed>(e => e.PromptId == opened.Prompt.Id, "the prompt closed");
        await CompletedAsync(naqel, transfer.Id);
        Assert.Equal([1, 2, 3], File.ReadAllBytes(Path.Combine(Downloads, "secret.bin")));
        Assert.Empty(await naqel.Prompts.ListAsync(Token));
        Assert.Equal(NaqelErrorCode.NotFound, await CodeOfAsync(() => naqel.Prompts.RespondAsync(opened.Prompt.Id, ProtectedResolver.Response("again"), Token)));
    }

    [Fact]
    public async Task An_account_signed_in_through_the_contracts_is_kept_encrypted_across_a_restart()
    {
        InstallTestPlugin();
        var naqel = await StartAsync();
        await using var events = new EventRecorder(naqel);
        await FolderAsync(naqel, "downloads", Downloads);
        var running = await naqel.Transfers.AddAsync(new AddTransferRequest(new Uri("greeting:whoami")) { Destination = ToDownloads }, Token);
        await Eventually.Async(() => naqel.Transfers.GetAsync(running.Id, Token).Result.Progress.Files is [{ Name: "nobody.txt" }], "the transfer runs without an account");
        Assert.Equal([new ServiceInfo("websites", "Websites"), new ServiceInfo("cloud", "Cloud") { PluginId = "Naqel.TestPlugin" }], await naqel.Accounts.ListServicesAsync(Token));

        var signingIn = naqel.Accounts.SignInAsync("cloud", cancellationToken: Token);
        var opened = await events.WaitForAsync<PromptOpened>(e => e.Prompt.Request.Key == "prompts.signIn", "the sign-in page was offered");
        // Worded from the catalogs of the plugin whose service it signs in to
        Assert.Equal("Naqel.TestPlugin", opened.Prompt.PluginId);
        Assert.Equal("Naqel.TestPlugin", Assert.Single(await naqel.Prompts.ListAsync(Token)).PluginId);
        await naqel.Prompts.RespondAsync(opened.Prompt.Id, FakeAccountProvider.Response("code-alice"), Token);
        var account = await signingIn;

        Assert.Equal("alice", account.Id);
        await events.WaitForAsync<AccountsChanged>(_ => true, "the accounts changed");
        Assert.DoesNotContain(await DatabaseColumnAsync("SELECT Value FROM Secrets"), value => value.Contains("refresh-0", StringComparison.Ordinal));
        await StopAsync(naqel);

        var again = await StartAsync();
        Assert.Equal([account], await again.Accounts.ListAsync(Token));
        // A transfer that goes on as Naqel starts has the accounts its plugin needs
        await Eventually.Async(() => again.Transfers.GetAsync(running.Id, Token).Result.Progress.Files is [{ Name: "alice.txt" }], "the transfer runs with the account");
        await again.Transfers.PauseAsync(running.Id, Token);
        await again.Accounts.SignOutAsync("cloud", "alice", Token);
        Assert.Empty(await again.Accounts.ListAsync(Token));
        Assert.Equal(NaqelErrorCode.NotFound, await CodeOfAsync(() => again.Accounts.SignOutAsync("cloud", "alice", Token)));
    }

    [Fact]
    public async Task A_link_over_http_that_needs_a_sign_in_fails_until_its_site_is_signed_in_to_which_lasts_across_a_restart()
    {
        _web = new FakeWeb(request => request.Headers.TryGetValues("Cookie", out var cookies) && cookies.Single() == "SID=secret-1" ? FakeWeb.File(request, "hello") : new HttpResponseMessage(HttpStatusCode.Unauthorized));
        var naqel = await StartAsync();
        await FolderAsync(naqel, "downloads", Downloads);
        var link = new Uri("https://files.site.test/a.txt");
        async Task<TransferInfo> FailsAsync(INaqel on, string name)
        {
            var transfer = await on.Transfers.AddAsync(new AddTransferRequest(new Uri(link, name)) { Destination = ToDownloads }, Token);
            await Eventually.Async(() => on.Transfers.GetAsync(transfer.Id, Token).Result.State == TransferStatus.Failed, "it failed");
            return await on.Transfers.GetAsync(transfer.Id, Token);
        }

        var failed = await FailsAsync(naqel, "a.txt");
        Assert.Equal((TransferErrorKind.Unauthorized, TransferSide.Source), (failed.Error!.Kind, failed.Error.Side));
        Assert.Equal("websites", (await naqel.Resolvers.ListAsync(Token)).Single(resolver => resolver.Name == failed.Resolver).Service);

        var signingIn = naqel.Accounts.SignInAsync("websites", link, Token);
        await Eventually.Async(() => naqel.Prompts.ListAsync(Token).Result.Count == 1, "it prompts");
        var asked = (await naqel.Prompts.ListAsync(Token))[0];
        Assert.Equal((null, "files.site.test"), (asked.PluginId, asked.Request.View.Blocks.OfType<FieldsBlock>().Single().Fields[0].Default));
        await naqel.Prompts.RespondAsync(asked.Id, new PromptResponse("signIn") { Values = new Dictionary<string, string> { ["site"] = "site.test", ["method"] = "cookies", ["cookies"] = "SID=secret-1" } }, Token);
        Assert.Equal(new AccountInfo("websites", "site.test", "site.test"), await signingIn);
        await naqel.Transfers.ResumeAsync(failed.Id, Token);
        await CompletedAsync(naqel, failed.Id);
        Assert.Equal("hello", await File.ReadAllTextAsync(Path.Combine(Downloads, "a.txt"), Token));
        Assert.DoesNotContain(await DatabaseColumnAsync("SELECT Value FROM Secrets"), value => value.Contains("secret-1", StringComparison.Ordinal));
        await StopAsync(naqel);

        var again = await StartAsync();
        await CompletedAsync(again, (await again.Transfers.AddAsync(new AddTransferRequest(new Uri(link, "b.txt")) { Destination = ToDownloads }, Token)).Id);
        await again.Accounts.SignOutAsync("websites", "site.test", Token);
        Assert.Equal(TransferErrorKind.Unauthorized, (await FailsAsync(again, "c.txt")).Error!.Kind);
    }

    [Fact]
    public async Task A_link_that_needs_an_account_says_at_which_service_which_is_signed_in_to_for_it()
    {
        var cloud = new FakeAccountProvider();
        var naqel = await StartAsync(builtIns:
        [
            new BuiltInPlugin("test.members", registry =>
            {
                registry.AddEngine(new MembersEngine("members"));
                registry.AddAccountProvider(cloud);
            }),
            new BuiltInPlugin("test.nobody", registry => registry.AddEngine(new MembersEngine("nobody")))
        ]);
        await using var events = new EventRecorder(naqel);
        var link = new Uri("members:clip?token=a b");

        var needed = await Assert.ThrowsAsync<NaqelException>(() => naqel.Transfers.InspectAsync(new InspectLinkRequest(link), Token));
        Assert.Equal((NaqelErrorCode.SignInNeeded, "For members only", "cloud"), (needed.Code, needed.Message, needed.Service));
        // One whose plugin signs in to nothing has nowhere to send the user
        var nowhere = await Assert.ThrowsAsync<NaqelException>(() => naqel.Transfers.InspectAsync(new InspectLinkRequest(new Uri("nobody:clip")), Token));
        Assert.Equal((NaqelErrorCode.Failed, null), (nowhere.Code, nowhere.Service));

        foreach (var signedInFor in new[] { link, null })
        {
            var signingIn = naqel.Accounts.SignInAsync("cloud", signedInFor, Token);
            await Eventually.Async(() => naqel.Prompts.ListAsync(Token).Result.Count == 1, "it prompts");
            await naqel.Prompts.RespondAsync((await naqel.Prompts.ListAsync(Token))[0].Id, FakeAccountProvider.Response("code-alice"), Token);
            await signingIn;
        }
        Assert.Equal([link, null], cloud.SignedInFor);
    }
}
