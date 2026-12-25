using Naqel.Files;
using Naqel.Manager.Tests.Fakes;
using Naqel.Plugins;

namespace Naqel.Manager.Tests;

/// <summary>
/// Prompting the user: a job awaits the response until the user gives it, declines, or nothing waits for it anymore,
/// and accounts sign in and get their tokens through their providers.
/// </summary>
public sealed class PromptTests : IAsyncDisposable
{
    private readonly string _temp = Path.Combine(Path.GetTempPath(), "NaqelPromptTests", Guid.NewGuid().ToString("N"));
    private readonly List<JobManager> _managers = [];
    private readonly ProtectedResolver _protected = new("open sesame");

    public PromptTests()
    {
        Directory.CreateDirectory(_temp);
        _protected.Files["secret.bin"] = [1, 2, 3];
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private Uri Output => new(Path.Combine(_temp, "out") + Path.DirectorySeparatorChar);

    public async ValueTask DisposeAsync()
    {
        foreach (var manager in _managers)
        {
            await manager.DisposeAsync();
        }
        try
        {
            Directory.Delete(_temp, recursive: true);
        }
        catch (IOException)
        {
            // A file may still be open on a failing test
        }
    }

    private async Task<JobManager> StartAsync(Action<JobManagerOptions>? configure = null)
    {
        var engineOptions = new NaqelEngineOptions();
        engineOptions.SourceResolvers.Add(_protected);
        engineOptions.TargetResolvers.Add(new FileTargetResolver());
        var options = new JobManagerOptions();
        options.Engines.Add(new NaqelEngine(engineOptions));
        configure?.Invoke(options);
        var manager = new JobManager(options);
        _managers.Add(manager);
        await manager.StartAsync(Token);
        return manager;
    }

    private static async Task EventuallyAsync(Func<bool> condition, string because)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        while (!condition())
        {
            try
            {
                await Task.Delay(5, timeout.Token);
            }
            catch (OperationCanceledException) when (!Token.IsCancellationRequested)
            {
                Assert.Fail($"Timed out waiting until {because}");
            }
        }
    }

    private static Task StateAsync(JobManager manager, string jobId, JobState state) =>
        EventuallyAsync(() => manager.Find(jobId)?.State == state, $"the job is {state}, not {manager.Find(jobId)?.State}");

    [Fact]
    public async Task A_job_awaits_the_response_to_its_prompt()
    {
        var observer = new RecordingObserver();
        var manager = await StartAsync(options => options.Observers.Add(observer));

        var job = await manager.AddAsync(new Uri("protected:secret.bin"), Output, cancellationToken: Token);
        await StateAsync(manager, job.Id, JobState.AwaitingResponse);

        var prompt = Assert.Single(manager.Prompts.Pending);
        Assert.Equal((job.Id, "prompts.password"), (prompt.Request.JobId, prompt.Request.Key));
        Assert.Equal(["open"], prompt.Request.Responses.Select(button => button.Key));

        Assert.True(manager.Prompts.Respond(prompt.Id, ProtectedResolver.Response("open sesame")));
        await StateAsync(manager, job.Id, JobState.Completed);

        Assert.Empty(manager.Prompts.Pending);
        Assert.Equal([1, 2, 3], File.ReadAllBytes(Path.Combine(_temp, "out", "secret.bin")));
        await EventuallyAsync(() => observer.Events.Any(e => e.Job.State == JobState.AwaitingResponse), "the observer heard the job awaited a response");
    }

    [Fact]
    public async Task A_host_can_respond_as_soon_as_a_prompt_opens()
    {
        var manager = await StartAsync();
        manager.Prompts.Opened += prompt => manager.Prompts.Respond(prompt.Id, ProtectedResolver.Response("open sesame"));

        var job = await manager.AddAsync(new Uri("protected:secret.bin"), Output, cancellationToken: Token);

        await StateAsync(manager, job.Id, JobState.Completed);
    }

    [Fact]
    public async Task A_prompt_needs_a_key_and_a_button_to_respond_with()
    {
        var manager = await StartAsync();
        var page = new ViewAction("page", "Open the page") { Url = new Uri("https://cloud.test/") };
        PluginView Buttons(params ViewAction[] buttons) => new() { Blocks = [new ActionsBlock(buttons)] };

        // One that isn't refused as it should be would wait for a response that never comes
        Task<PromptResponse> Prompt(string key, PluginView view) =>
            manager.Prompts.General.PromptAsync(new PromptRequest(key, "Sure?", view), Token).WaitAsync(TimeSpan.FromSeconds(10), Token);

        // None, only one that opens a page, or one in a group, is no response
        foreach (var view in new[] { new PluginView(), Buttons(page), new PluginView { Blocks = [new GroupBlock("more", "More", Buttons(new ViewAction("yes", "Yes")).Blocks)] } })
        {
            await Assert.ThrowsAsync<ArgumentException>(() => Prompt("prompts.sure", view));
        }
        await Assert.ThrowsAsync<ArgumentException>(() => Prompt(" ", Buttons(new ViewAction("yes", "Yes"))));
        Assert.Empty(manager.Prompts.Pending);

        var prompted = Prompt("prompts.sure", Buttons(page, new ViewAction("yes", "Yes")));
        Assert.Equal(["yes"], Assert.Single(manager.Prompts.Pending).Request.Responses.Select(button => button.Key));
        manager.Prompts.Respond(manager.Prompts.Pending[0].Id, new PromptResponse("yes"));
        Assert.Equal("yes", (await prompted).Action);
    }

    [Fact]
    public async Task A_declined_prompt_fails_the_job_as_its_plugin_decides()
    {
        var manager = await StartAsync();
        var job = await manager.AddAsync(new Uri("protected:secret.bin"), Output, cancellationToken: Token);
        await StateAsync(manager, job.Id, JobState.AwaitingResponse);

        manager.Prompts.Respond(manager.Prompts.Pending[0].Id, PromptResponse.Declined);
        await StateAsync(manager, job.Id, JobState.Failed);

        Assert.Equal(TransferErrorKind.AccessDenied, manager.Find(job.Id)!.Error!.Kind);
    }

    [Fact]
    public async Task Removing_or_pausing_a_job_closes_its_prompt_and_resuming_prompts_again()
    {
        var manager = await StartAsync();
        var paused = await manager.AddAsync(new Uri("protected:secret.bin"), Output, cancellationToken: Token);
        var removed = await manager.AddAsync(new Uri("protected:secret.bin"), new Uri(Path.Combine(_temp, "other") + Path.DirectorySeparatorChar), cancellationToken: Token);
        await StateAsync(manager, paused.Id, JobState.AwaitingResponse);
        await StateAsync(manager, removed.Id, JobState.AwaitingResponse);
        Assert.Equal(2, manager.Prompts.Pending.Count);

        await manager.RemoveAsync(removed.Id, cancellationToken: Token);
        await manager.PauseAsync(paused.Id, Token);

        await EventuallyAsync(() => manager.Prompts.Pending.Count == 0, "no prompt is open anymore");
        Assert.Equal(JobState.Paused, manager.Find(paused.Id)!.State);

        await manager.ResumeAsync(paused.Id, Token);
        await StateAsync(manager, paused.Id, JobState.AwaitingResponse);
        Assert.Equal(3, _protected.Asked);
    }

    [Fact]
    public async Task A_job_awaiting_a_response_keeps_its_place_in_the_queue()
    {
        var manager = await StartAsync(options => options.MaxActiveJobs = 1);
        var first = await manager.AddAsync(new Uri("protected:secret.bin"), Output, cancellationToken: Token);
        var second = await manager.AddAsync(new Uri("protected:secret.bin"), Output, cancellationToken: Token);
        await StateAsync(manager, first.Id, JobState.AwaitingResponse);

        await Task.Delay(50, Token);

        Assert.Equal(JobState.Queued, manager.Find(second.Id)!.State);
    }

    [Fact]
    public async Task An_account_signs_in_through_its_provider_and_hands_out_tokens()
    {
        var provider = new FakeAccountProvider();
        var secrets = new MemorySecretStore();
        var manager = await StartAsync(options =>
        {
            options.AccountProviders.Add(provider);
            options.Secrets = secrets;
        });
        manager.Prompts.Opened += prompt =>
        {
            Assert.Equal(("prompts.signIn", "Sign in to Cloud"), (prompt.Request.Key, prompt.Request.Title));
            Assert.Null(prompt.Request.JobId);
            manager.Prompts.Respond(prompt.Id, FakeAccountProvider.Response("code-alice"));
        };

        var account = await manager.Accounts.SignInAsync("cloud", cancellationToken: Token);

        Assert.Equal(new AccountInfo("cloud", "alice", "alice@cloud.test"), account);
        Assert.Equal([account], manager.Accounts.OfService("cloud"));
        Assert.Equal("token-for-alice-refresh-0", await manager.Accounts.GetTokenAsync("cloud", "alice", refresh: false, Token));
        Assert.Equal("token-for-alice-refresh-1", await manager.Accounts.GetTokenAsync("cloud", "alice", refresh: true, Token));
        Assert.Equal("token-for-alice-refresh-1", await manager.Accounts.GetTokenAsync("cloud", "alice", refresh: false, Token));
    }

    [Fact]
    public async Task Accounts_survive_a_restart_and_signing_out_forgets_their_secrets()
    {
        var provider = new FakeAccountProvider();
        var secrets = new MemorySecretStore();
        var manager = await StartAsync(options =>
        {
            options.AccountProviders.Add(provider);
            options.Secrets = secrets;
        });
        manager.Prompts.Opened += prompt => manager.Prompts.Respond(prompt.Id, FakeAccountProvider.Response("code-bob"));
        await manager.Accounts.SignInAsync("cloud", cancellationToken: Token);
        await manager.DisposeAsync();

        var restarted = await StartAsync(options =>
        {
            options.AccountProviders.Add(provider);
            options.Secrets = secrets;
        });
        Assert.Equal(["bob"], restarted.Accounts.All.Select(account => account.Id));

        await restarted.Accounts.SignOutAsync("cloud", "bob", Token);

        Assert.Empty(restarted.Accounts.All);
        Assert.Single(provider.SignedOut);
        Assert.Null(await secrets.GetAsync("naqel.account:cloud:bob", "refresh", Token));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => restarted.Accounts.GetTokenAsync("cloud", "bob", refresh: false, Token));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => restarted.Accounts.SignInAsync("unknown", cancellationToken: Token));
    }
}
