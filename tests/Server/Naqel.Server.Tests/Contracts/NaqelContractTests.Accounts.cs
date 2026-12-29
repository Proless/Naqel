using System.Text.Json;
using Microsoft.Data.Sqlite;
using Naqel.Application;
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

        var job = await naqel.Jobs.AddAsync(new AddJobRequest(new Uri("protected:secret.bin")) { Destination = ToDownloads }, Token);

        var opened = await events.WaitForAsync<PromptOpened>(e => e.Prompt.Request.JobId == job.Id, "the prompt opened");
        // Its view, with a field for the password and a button to respond with
        var view = opened.Prompt.Request.View;
        Assert.Equal(("prompts.password", "secret.bin"), (opened.Prompt.Request.Key, view.Title));
        Assert.Equal(SettingKind.Secret, Assert.Single(Assert.IsType<FieldsBlock>(view.Blocks[0]).Fields).Kind);
        Assert.Equal([opened.Prompt.Id], (await naqel.Prompts.ListAsync(Token)).Select(prompt => prompt.Id));
        await Eventually.Async(() => naqel.Jobs.GetAsync(job.Id, Token).Result.State == JobState.AwaitingResponse, "the job awaits the response");

        // Only a button it has is a response
        var wrong = await Assert.ThrowsAsync<NaqelException>(() => naqel.Prompts.RespondAsync(opened.Prompt.Id, new PromptResponse("close"), Token));
        Assert.Equal((NaqelErrorCode.InvalidArgument, "prompts.noButton"), (wrong.Code, wrong.Key));
        Assert.Single(await naqel.Prompts.ListAsync(Token));
        await naqel.Prompts.RespondAsync(opened.Prompt.Id, ProtectedResolver.Response("open sesame"), Token);

        await events.WaitForAsync<PromptClosed>(e => e.PromptId == opened.Prompt.Id, "the prompt closed");
        await CompletedAsync(naqel, job.Id);
        Assert.Equal([1, 2, 3], File.ReadAllBytes(Path.Combine(Downloads, "secret.bin")));
        Assert.Empty(await naqel.Prompts.ListAsync(Token));
        Assert.Equal(NaqelErrorCode.NotFound, await CodeOfAsync(() => naqel.Prompts.RespondAsync(opened.Prompt.Id, ProtectedResolver.Response("again"), Token)));
    }

    [Fact]
    public async Task An_account_signed_in_through_the_contracts_is_kept_encrypted_across_a_restart()
    {
        InstallTestPlugin();
        var cloud = new BuiltInPlugin("test.cloud", registry => registry.AddAccountProvider(new FakeAccountProvider()));
        var naqel = await StartAsync(builtIns: cloud);
        await using var events = new EventRecorder(naqel);
        await FolderAsync(naqel, "downloads", Downloads);
        var running = await naqel.Jobs.AddAsync(new AddJobRequest(new Uri("greeting:whoami")) { Destination = ToDownloads }, Token);
        await Eventually.Async(() => naqel.Jobs.GetAsync(running.Id, Token).Result.Progress.Files is [{ Name: "nobody.txt" }], "the job runs without an account");
        Assert.Equal([new ServiceInfo("cloud", "Cloud") { PluginId = "test.cloud" }], await naqel.Accounts.ListServicesAsync(Token));

        var signingIn = naqel.Accounts.SignInAsync("cloud", cancellationToken: Token);
        var opened = await events.WaitForAsync<PromptOpened>(e => e.Prompt.Request.Key == "prompts.signIn", "the sign-in page was offered");
        // Worded from the catalogs of the plugin whose service it signs in to
        Assert.Equal("test.cloud", opened.Prompt.PluginId);
        Assert.Equal("test.cloud", Assert.Single(await naqel.Prompts.ListAsync(Token)).PluginId);
        await naqel.Prompts.RespondAsync(opened.Prompt.Id, FakeAccountProvider.Response("code-alice"), Token);
        var account = await signingIn;

        Assert.Equal("alice", account.Id);
        await events.WaitForAsync<AccountsChanged>(_ => true, "the accounts changed");
        Assert.DoesNotContain(await DatabaseColumnAsync("SELECT Value FROM Secrets"), value => value.Contains("refresh-0", StringComparison.Ordinal));
        await StopAsync(naqel);

        var again = await StartAsync(builtIns: cloud);
        Assert.Equal([account], await again.Accounts.ListAsync(Token));
        // A job that goes on as Naqel starts has the accounts its plugin needs
        await Eventually.Async(() => again.Jobs.GetAsync(running.Id, Token).Result.Progress.Files is [{ Name: "alice.txt" }], "the job runs with the account");
        await again.Jobs.PauseAsync(running.Id, Token);
        await again.Accounts.SignOutAsync("cloud", "alice", Token);
        Assert.Empty(await again.Accounts.ListAsync(Token));
        Assert.Equal(NaqelErrorCode.NotFound, await CodeOfAsync(() => again.Accounts.SignOutAsync("cloud", "alice", Token)));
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

        var needed = await Assert.ThrowsAsync<NaqelException>(() => naqel.Jobs.InspectAsync(new InspectLinkRequest(link), Token));
        Assert.Equal((NaqelErrorCode.SignInNeeded, "For members only", "cloud"), (needed.Code, needed.Message, needed.Service));
        // One whose plugin signs in to nothing has nowhere to send the user
        var nowhere = await Assert.ThrowsAsync<NaqelException>(() => naqel.Jobs.InspectAsync(new InspectLinkRequest(new Uri("nobody:clip")), Token));
        Assert.Equal((NaqelErrorCode.Failed, null), (nowhere.Code, nowhere.Service));

        foreach (var reference in new[] { link, null })
        {
            var signingIn = naqel.Accounts.SignInAsync("cloud", reference, Token);
            await Eventually.Async(() => naqel.Prompts.ListAsync(Token).Result.Count == 1, "it prompts");
            await naqel.Prompts.RespondAsync((await naqel.Prompts.ListAsync(Token))[0].Id, FakeAccountProvider.Response("code-alice"), Token);
            await signingIn;
        }
        Assert.Equal([link, null], cloud.SignedInFor);
    }
}
