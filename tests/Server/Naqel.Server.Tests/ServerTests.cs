using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Naqel.Application;
using Naqel.Contracts;
using Naqel.Manager.Tests.Fakes;
using Naqel.Plugins;

namespace Naqel.Server.Tests;

/// <summary>
/// The server through its API, as any client sees it: jobs from adding to removing, storage locations, prompts
/// responded to while their job waits, settings, errors as problem details with the contracts' codes, the events over
/// SignalR, and the OpenAPI description.
/// </summary>
public sealed class ServerTests : IAsyncLifetime
{
    private readonly string _temp = Path.Combine(Path.GetTempPath(), "NaqelServerTests", Guid.NewGuid().ToString("N"));
    private readonly List<ServerFactory> _servers = [];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public async ValueTask DisposeAsync()
    {
        foreach (var server in _servers)
        {
            await server.DisposeAsync();
        }
        try
        {
            Directory.Delete(_temp, recursive: true);
        }
        catch (IOException)
        {
            // SQLite may still be letting go of the database
        }
    }

    private HttpClient Start(params BuiltInPlugin[] builtIns)
    {
        var server = new ServerFactory(Path.Combine(_temp, "data"), builtIns);
        _servers.Add(server);
        return server.Api();
    }

    private string Folder(string name) => Directory.CreateDirectory(Path.Combine(_temp, name)).FullName;

    private static async Task<LocationInfo> FolderAsync(HttpClient api, string name, string path)
    {
        using var response = await api.PostAsync("locations", new AddLocationRequest(name, NaqelApp.FolderKind)
        {
            Settings = new Dictionary<string, string> { ["path"] = path }
        });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.ReadAsync<LocationInfo>())!;
    }

    private static async Task<JobInfo> JobInStateAsync(HttpClient api, string jobId, JobState state)
    {
        JobInfo? job = null;
        await Eventually.Async(async () => (job = await api.GetAsync<JobInfo>($"jobs/{jobId}")).State == state, $"the job is {state}");
        return job!;
    }

    [Fact]
    public async Task A_file_or_folder_is_downloaded_as_browsers_do_it_and_goes_on_after_a_break()
    {
        var api = Start();
        var media = Folder("media");
        await FolderAsync(api, "media", media);
        File.WriteAllText(Path.Combine(media, "page ä.html"), "<script>0123456789</script>");
        async Task<HttpResponseMessage> GetAsync(string path, HttpMethod? method = null, long? from = null, string? ifRange = null)
        {
            using var request = new HttpRequestMessage(method ?? HttpMethod.Get, new Uri($"locations/media/content?path={Uri.EscapeDataString(path)}", UriKind.Relative));
            if (from != null)
            {
                request.Headers.Range = new(from, null);
                request.Headers.IfRange = ifRange == null ? null : new(ifRange);
            }
            return await api.SendAsync(request, Token);
        }

        using var file = await GetAsync("page ä.html");
        using var head = await GetAsync("page ä.html", HttpMethod.Head);
        var version = file.Headers.ETag!.Tag;
        using var rest = await GetAsync("page ä.html", from: 20, ifRange: version);
        using var folder = await GetAsync("");

        // It's saved, never shown, whatever is in it
        Assert.Equal(("attachment", "page ä.html"), (file.Content.Headers.ContentDisposition!.DispositionType, file.Content.Headers.ContentDisposition.FileNameStar));
        Assert.Equal("application/octet-stream", file.Content.Headers.ContentType!.MediaType);
        Assert.Equal(["nosniff"], file.Headers.GetValues("X-Content-Type-Options"));
        Assert.Equal(["bytes"], file.Headers.AcceptRanges);
        Assert.Equal((27, version), (head.Content.Headers.ContentLength, head.Headers.ETag!.Tag));
        Assert.Equal((HttpStatusCode.PartialContent, "script>"), (rest.StatusCode, await rest.Content.ReadAsStringAsync(Token)));
        Assert.Equal(("media.zip", "application/zip"), (folder.Content.Headers.ContentDisposition!.FileNameStar, folder.Content.Headers.ContentType!.MediaType));
        Assert.Equal(folder.Content.Headers.ContentLength, (await folder.Content.ReadAsByteArrayAsync(Token)).Length);

        // Several, where their archive says, as their folder's ZIP file is
        using var created = await api.PostAsync("locations/media/archives", new CreateArchiveRequest(["page ä.html"]));
        using var archive = await api.GetAsync(created.Headers.Location, Token);
        Assert.Equal((HttpStatusCode.Created, "media.zip", "bytes"), (created.StatusCode, archive.Content.Headers.ContentDisposition!.FileNameStar, string.Join(',', archive.Headers.AcceptRanges)));
        Assert.Equal(await folder.Content.ReadAsByteArrayAsync(Token), await archive.Content.ReadAsByteArrayAsync(Token));

        // Changed, it's sent from its start
        File.WriteAllText(Path.Combine(media, "page ä.html"), "other");
        using var changed = await GetAsync("page ä.html", from: 20, ifRange: version);
        Assert.Equal((HttpStatusCode.OK, "other"), (changed.StatusCode, await changed.Content.ReadAsStringAsync(Token)));
        using var missing = await GetAsync("nothing");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal("locations.pathNotFound", (await missing.ProblemAsync()).GetProperty("key").GetString());

        // A server that stops doesn't wait until it's sent
        File.WriteAllBytes(Path.Combine(media, "large.bin"), new byte[20_000_000]);
        using var large = await api.GetAsync(new Uri("locations/media/content?path=large.bin", UriKind.Relative), HttpCompletionOption.ResponseHeadersRead, Token);
        _servers[0].Services.GetRequiredService<IHostApplicationLifetime>().StopApplication();
        await Assert.ThrowsAnyAsync<HttpRequestException>(() => large.Content.CopyToAsync(Stream.Null, Token).WaitAsync(TimeSpan.FromSeconds(20), Token));
    }

    [Theory]
    [InlineData("image/png")]
    [InlineData(null)]
    public async Task An_upload_takes_its_content_whatever_type_a_client_says(string? type)
    {
        var api = Start();
        var media = Folder("media");
        await FolderAsync(api, "media", media);
        using var created = await api.PostAsync("locations/media/uploads", new CreateUploadRequest("a.png", 5));
        var upload = await created.ReadAsync<LocationUpload>();

        using var content = new ByteArrayContent([1, 2, 3, 4, 5]);
        content.Headers.ContentType = type == null ? null : new(type);
        using var written = await api.PutAsync(new Uri($"locations/media/uploads/{upload!.Id}?offset=0", UriKind.Relative), content, Token);
        using var completed = await api.PostAsync(new Uri($"locations/media/uploads/{upload.Id}/complete", UriKind.Relative), null, Token);

        Assert.Equal((HttpStatusCode.Created, HttpStatusCode.OK, HttpStatusCode.OK), (created.StatusCode, written.StatusCode, completed.StatusCode));
        Assert.Equal([1, 2, 3, 4, 5], File.ReadAllBytes(Path.Combine(media, "a.png")));
    }

    [Fact]
    public async Task Info_says_which_naqel_it_is_and_that_it_saves_only_to_its_locations()
    {
        var api = Start();

        var info = await api.GetAsync<NaqelInfo>("/api/info");

        Assert.Equal("1.2.3-test", info.Version);
        Assert.Equal([NaqelContract.Version], info.ContractVersions);
        Assert.False(info.LocalFiles);
    }

    [Fact]
    public async Task A_job_is_added_followed_changed_and_removed_through_the_api()
    {
        var api = Start();
        var input = Folder("in");
        var output = Folder("out");
        await File.WriteAllTextAsync(Path.Combine(input, "a.txt"), "hello server", Token);
        await FolderAsync(api, "in", input);
        var location = await FolderAsync(api, "out", output);
        Assert.Equal(new Uri("location://out/"), location.Uri);

        using var added = await api.PostAsync("jobs", new AddJobRequest(new Uri("location://in/a.txt")) { Destination = location.Uri, Labels = ["first"] });

        Assert.Equal(HttpStatusCode.Created, added.StatusCode);
        var job = (await added.ReadAsync<JobInfo>())!;
        Assert.Equal($"/api/v1/jobs/{job.Id}", added.Headers.Location?.OriginalString);
        Assert.Equal(["first"], job.Labels);
        await JobInStateAsync(api, job.Id, JobState.Completed);
        Assert.Equal("hello server", await File.ReadAllTextAsync(Path.Combine(output, "a.txt"), Token));
        Assert.Equal([job.Id], (await api.GetAsync<List<JobInfo>>("jobs")).Select(j => j.Id));

        using (var labels = await api.PutAsync($"jobs/{job.Id}/labels", new[] { "a", "b" }))
        {
            Assert.Equal(HttpStatusCode.NoContent, labels.StatusCode);
        }
        using (var limits = await api.PutAsync($"jobs/{job.Id}/limits", new JobLimits { MaxBytesPerSecond = 1000, MaxConnections = 2 }))
        {
            Assert.Equal(HttpStatusCode.NoContent, limits.StatusCode);
        }
        var changed = await api.GetAsync<JobInfo>($"jobs/{job.Id}");
        Assert.Equal(["a", "b"], changed.Labels.Order());
        Assert.Equal(new JobLimits { MaxBytesPerSecond = 1000, MaxConnections = 2 }, changed.Limits);

        using (var removed = await api.DeleteAsync(new Uri($"jobs/{job.Id}?deleteData=true", UriKind.Relative), Token))
        {
            Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
        }
        using var gone = await api.GetAsync(new Uri($"jobs/{job.Id}", UriKind.Relative), Token);
        Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);
        Assert.False(File.Exists(Path.Combine(output, "a.txt")));
    }

    [Fact]
    public async Task Locations_and_their_kinds_are_listed_and_removed()
    {
        var api = Start();
        await FolderAsync(api, "media", Folder("media"));

        var kinds = await api.GetAsync<List<StorageKindInfo>>("storage-kinds");
        var locations = await api.GetAsync<List<LocationInfo>>("locations");

        Assert.Contains(kinds, kind => kind.Kind == NaqelApp.FolderKind && kind.Settings.Any(setting => setting.Key == "path"));
        Assert.Equal(["media"], locations.Select(location => location.Name));
        using var removed = await api.DeleteAsync(new Uri("locations/media", UriKind.Relative), Token);
        Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
        Assert.Empty(await api.GetAsync<List<LocationInfo>>("locations"));
    }

    [Fact]
    public async Task Settings_are_read_and_replaced()
    {
        var api = Start();

        using var response = await api.PutAsync("settings", new NaqelSettings { MaxActiveJobs = 5, ConnectionsPerJob = 2, MaxBytesPerSecond = 4096 });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var settings = await api.GetAsync<NaqelSettings>("settings");
        Assert.Equal((5, 2, 4096L), (settings.MaxActiveJobs, settings.ConnectionsPerJob, settings.MaxBytesPerSecond));
    }

    [Fact]
    public async Task What_cant_be_done_comes_back_as_problem_details_with_the_contracts_code()
    {
        var api = Start();
        await FolderAsync(api, "downloads", Folder("downloads"));

        await AssertProblemAsync(HttpStatusCode.NotFound, NaqelErrorCode.NotFound, api.GetAsync(new Uri("jobs/nothing", UriKind.Relative), Token));
        await AssertProblemAsync(HttpStatusCode.Conflict, NaqelErrorCode.AlreadyExists,
            api.PostAsync("locations", new AddLocationRequest("downloads", NaqelApp.FolderKind) { Settings = new Dictionary<string, string> { ["path"] = Folder("other") } }));
        await AssertProblemAsync(HttpStatusCode.UnprocessableEntity, NaqelErrorCode.UnsupportedLink,
            api.PostAsync("jobs", new AddJobRequest(new Uri("nothing://handles/this")) { Destination = new Uri("location://downloads/") }));
        // A server saves only to its storage locations
        await AssertProblemAsync(HttpStatusCode.BadRequest, NaqelErrorCode.InvalidArgument,
            api.PostAsync("jobs", new AddJobRequest(new Uri("location://downloads/a.txt")) { Destination = new Uri(Folder("elsewhere")) }));
        await AssertProblemAsync(HttpStatusCode.BadRequest, NaqelErrorCode.InvalidArgument, api.PutAsync("settings", new NaqelSettings { ConnectionsPerJob = 0 }));
        await AssertProblemAsync(HttpStatusCode.NotFound, NaqelErrorCode.NotFound,
            api.PostAsync("prompts/nothing/response", new PromptResponse("yes")));

        // What the API can't read: malformed JSON, and a value the contracts' records refuse
        await AssertProblemAsync(HttpStatusCode.BadRequest, NaqelErrorCode.InvalidArgument,
            api.PostAsync(new Uri("jobs", UriKind.Relative), new StringContent("{", System.Text.Encoding.UTF8, "application/json"), Token));
        await AssertProblemAsync(HttpStatusCode.BadRequest, NaqelErrorCode.InvalidArgument,
            api.PutAsync(new Uri("jobs/any/limits", UriKind.Relative), new StringContent("""{"maxConnections":0}""", System.Text.Encoding.UTF8, "application/json"), Token));
    }

    [Fact]
    public async Task One_link_that_cant_be_read_keeps_none_of_the_others_from_being_added()
    {
        var api = Start();
        using var location = await api.PostAsync("locations", new AddLocationRequest("downloads", NaqelApp.FolderKind) { Settings = new Dictionary<string, string> { ["path"] = Folder("downloads") } });
        location.EnsureSuccessStatusCode();

        // As a browser sends what was pasted, a host no link can have among them
        using var response = await api.PostAsync(new Uri("jobs/batch", UriKind.Relative), new StringContent("""
            [
                { "reference": "https://ex*mple.com/a.iso", "destination": "location://downloads/" },
                { "reference": "location://downloads/a.txt", "destination": "location://downloads/" }
            ]
            """, System.Text.Encoding.UTF8, "application/json"), Token);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var results = await response.Content.ReadFromJsonAsync<JsonElement>(Token);
        Assert.Equal("jobs.linkNotAbsolute", results[0].GetProperty("error").GetProperty("key").GetString());
        Assert.Equal(JsonValueKind.Null, results[0].GetProperty("job").ValueKind);
        Assert.Equal(JsonValueKind.Null, results[1].GetProperty("error").ValueKind);
        Assert.Equal("location://downloads/a.txt", results[1].GetProperty("job").GetProperty("reference").GetString());
    }

    private static async Task AssertProblemAsync(HttpStatusCode status, NaqelErrorCode code, Task<HttpResponseMessage> request)
    {
        using var response = await request;
        Assert.Equal(status, response.StatusCode);
        var problem = await response.ProblemAsync();
        Assert.Equal((int)status, problem.GetProperty("status").GetInt32());
        Assert.Equal(code.ToString(), problem.GetProperty("code").GetString());
        Assert.False(string.IsNullOrEmpty(problem.GetProperty("detail").GetString()));
    }

    [Fact]
    public async Task A_prompt_comes_with_the_events_and_its_job_awaits_the_response_through_the_api()
    {
        var protectedFiles = new ProtectedResolver("open sesame");
        protectedFiles.Files["secret.bin"] = [1, 2, 3];
        var api = Start(new BuiltInPlugin("test.protected", registry => registry.AddResolver(new TransferResolver { Sources = protectedFiles })));
        var downloads = Folder("downloads");
        await FolderAsync(api, "downloads", downloads);
        await using var events = await HubEvents.SubscribeAsync(_servers[^1]);

        using var added = await api.PostAsync("jobs", new AddJobRequest(new Uri("protected:secret.bin")) { Destination = new Uri("location://downloads/") });
        var job = (await added.ReadAsync<JobInfo>())!;

        var opened = await events.WaitForAsync<PromptOpened>(e => e.Prompt.Request.JobId == job.Id, "the prompt opened");
        Assert.Equal("password", Assert.Single(Assert.IsType<FieldsBlock>(opened.Prompt.Request.View.Blocks[0]).Fields).Key);
        Assert.Equal([opened.Prompt.Id], (await api.GetAsync<List<PromptInfo>>("prompts")).Select(prompt => prompt.Id));
        await JobInStateAsync(api, job.Id, JobState.AwaitingResponse);

        using (var responded = await api.PostAsync($"prompts/{opened.Prompt.Id}/response", ProtectedResolver.Response("open sesame")))
        {
            Assert.Equal(HttpStatusCode.NoContent, responded.StatusCode);
        }

        await events.WaitForAsync<PromptClosed>(e => e.PromptId == opened.Prompt.Id, "the prompt closed");
        await events.WaitForAsync<JobChanged>(e => e.Job.Id == job.Id && e.Kind == JobEventKind.Completed, "the job completed");
        await events.WaitForAsync<JobsProgressed>(e => e.Jobs.Any(progress => progress.JobId == job.Id), "its progress was reported");
        Assert.Equal([1, 2, 3], await File.ReadAllBytesAsync(Path.Combine(downloads, "secret.bin"), Token));
        Assert.Empty(await api.GetAsync<List<PromptInfo>>("prompts"));
    }

    [Fact]
    public async Task A_sign_in_goes_on_when_its_request_ends_before_the_user_responds()
    {
        var api = Start(new BuiltInPlugin("test.cloud", registry => registry.AddAccountProvider(new FakeAccountProvider())));
        await using var events = await HubEvents.SubscribeAsync(_servers[^1]);

        // As a proxy in front ends it, while the user is on the service's page
        using var request = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var signingIn = api.PostAsJsonAsync(new Uri("accounts/cloud", UriKind.Relative), new { reference = (Uri?)null }, request.Token);
        var opened = await events.WaitForAsync<PromptOpened>(_ => true, "the prompt opened");
        await request.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => signingIn);

        using var responded = await api.PostAsync($"prompts/{opened.Prompt.Id}/response", FakeAccountProvider.Response("code-alice"));
        Assert.Equal(HttpStatusCode.NoContent, responded.StatusCode);
        await events.WaitForAsync<AccountsChanged>(_ => true, "the account is there");
        Assert.Equal("alice", Assert.Single(await api.GetAsync<List<AccountInfo>>("accounts")).Id);
    }

    [Fact]
    public async Task The_configuration_sets_the_data_folder_and_the_catalogs_first_sources()
    {
        // As the environment configures it: NAQEL_DATA and NAQEL_PLUGINSOURCES__0, without the tests' own options
        var data = Path.Combine(_temp, "configured");
        await using var server = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Data", data);
            builder.UseSetting("PluginSources:0", "/app/feed");
            builder.UseSetting("PluginSources:1", "https://api.nuget.org/v3/index.json");
        });
        var api = server.CreateClient();

        var settings = await api.GetAsync<NaqelSettings>("api/v1/settings");
        var info = await api.GetAsync<NaqelInfo>("api/info");

        Assert.Equal([new PluginSource("feed", "/app/feed"), new PluginSource("nuget.org", "https://api.nuget.org/v3/index.json")], settings.PluginSources);
        Assert.False(info.LocalFiles);
        Assert.True(File.Exists(Path.Combine(data, "naqel.db")));
    }

    [Fact]
    public async Task The_web_ui_is_served_to_anyone_with_its_page_for_its_own_addresses_and_its_assets_kept()
    {
        var web = Folder("web");
        Directory.CreateDirectory(Path.Combine(web, "assets"));
        await File.WriteAllTextAsync(Path.Combine(web, "index.html"), "<div id=app></div>", Token);
        await File.WriteAllTextAsync(Path.Combine(web, "assets", "index-abc123.js"), "console.log(1)", Token);
        var server = new ServerFactory(Path.Combine(_temp, "data")) { WebRoot = web, Password = "a password" };
        _servers.Add(server);
        var browser = server.CreateClient();

        foreach (var page in new[] { "/", "/downloads/active", "/sign-in?next=%2Fsettings", "/settings/plugins/http", "/pages/real-debrid/account" })
        {
            using var response = await browser.GetAsync(new Uri(page, UriKind.Relative), Token);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("<div id=app></div>", await response.Content.ReadAsStringAsync(Token));
            Assert.Equal("no-cache", response.Headers.CacheControl?.ToString());
        }
        using (var asset = await browser.GetAsync(new Uri("/assets/index-abc123.js", UriKind.Relative), Token))
        {
            Assert.Equal(HttpStatusCode.OK, asset.StatusCode);
            Assert.Equal("public, max-age=31536000, immutable", asset.Headers.CacheControl?.ToString());
        }

        // The API isn't the UI: an unknown operation is a problem, and what the server has still needs a sign-in
        using (var unknown = await browser.GetAsync(new Uri("/api/v1/nothing/here", UriKind.Relative), Token))
        {
            Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
            Assert.Equal("application/problem+json", unknown.Content.Headers.ContentType?.MediaType);
        }
        using var jobs = await browser.GetAsync(new Uri("/api/v1/jobs", UriKind.Relative), Token);
        Assert.Equal(HttpStatusCode.Unauthorized, jobs.StatusCode);
    }

    [Theory]
    [InlineData("gzip, deflate, br, zstd", "br", "brotli")]
    [InlineData("gzip, deflate", "gzip", "zipped")]
    [InlineData("br;q=0, gzip", "gzip", "zipped")]
    [InlineData("br;q=0.5, gzip", "gzip", "zipped")]
    [InlineData("br;q=0", null, "console.log(1)")]
    [InlineData("zstd", null, "console.log(1)")]
    [InlineData(null, null, "console.log(1)")]
    public async Task The_web_uis_files_are_sent_as_the_compressed_copy_the_browser_takes(string? accepted, string? encoding, string sent)
    {
        var web = Folder("web");
        Directory.CreateDirectory(Path.Combine(web, "assets"));
        var asset = Path.Combine(web, "assets", "index-abc123.js");
        await File.WriteAllTextAsync(asset, "console.log(1)", Token);
        await File.WriteAllTextAsync(asset + ".br", "brotli", Token);
        await File.WriteAllTextAsync(asset + ".gz", "zipped", Token);
        await File.WriteAllTextAsync(Path.Combine(web, "assets", "plain.js"), "alone", Token);
        var server = new ServerFactory(Path.Combine(_temp, "data")) { WebRoot = web };
        _servers.Add(server);
        var browser = server.CreateClient();
        if (accepted != null)
        {
            browser.DefaultRequestHeaders.Add("Accept-Encoding", accepted);
        }

        using var response = await browser.GetAsync(new Uri("/assets/index-abc123.js", UriKind.Relative), Token);
        using var plain = await browser.GetAsync(new Uri("/assets/plain.js", UriKind.Relative), Token);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(sent, await response.Content.ReadAsStringAsync(Token));
        Assert.Equal(encoding is null ? [] : [encoding], response.Content.Headers.ContentEncoding);
        Assert.Equal("text/javascript", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(["Accept-Encoding"], response.Headers.Vary);
        Assert.Equal("public, max-age=31536000, immutable", response.Headers.CacheControl?.ToString());
        // A file without copies is sent as it is
        Assert.Equal("alone", await plain.Content.ReadAsStringAsync(Token));
        Assert.Empty(plain.Content.Headers.ContentEncoding);
    }

    [Fact]
    public async Task The_openapi_description_names_every_operation()
    {
        var api = Start();

        var document = await api.GetAsync<JsonElement>("/api/openapi/v1.json");

        var operations = document.GetProperty("paths").EnumerateObject()
            .SelectMany(path => path.Value.EnumerateObject().Select(operation => operation.Value.GetProperty("operationId").GetString()))
            .ToHashSet();
        Assert.Equal("Naqel", document.GetProperty("info").GetProperty("title").GetString());
        string[] expected =
        [
            "GetInfo", "ListJobs", "GetSpeedHistory", "GetJob", "GetJobView", "GetJobLinks", "AddJob", "AddJobs", "InspectLink", "PauseJob", "ResumeJob", "RemoveJob", "PauseJobs", "ResumeJobs", "RemoveJobs", "SetJobLimits", "SetJobLabels", "StoreFile", "SetJobResolver", "ListResolvers", "FindResolvers",
            "ListStorageKinds", "ListLocations", "AddLocation", "UpdateLocation", "TestLocation", "TestLocationSettings", "GetLocationDetails", "UseLocationWithoutMount", "RemoveLocation", "BrowseLocation",
            "ReadLocationContent", "CreateLocationArchive", "ReadLocationArchive", "CreateLocationUpload", "GetLocationUpload", "WriteLocationUpload", "CompleteLocationUpload", "CancelLocationUpload",
            "CreateLocationFolder", "MoveLocationItem", "TrashLocationItem", "ListLocationTrash", "RestoreLocationItem", "DeleteTrashedItem", "EmptyLocationTrash", "ListPrompts", "RespondToPrompt",
            "ListAccounts", "ListServices", "SignIn", "SignOut", "ListPlugins", "ListPluginSources", "SearchPlugins", "GetPluginUpdates", "InstallPlugin", "InstallPluginFile", "RemovePlugin", "EnablePlugin", "DisablePlugin",
            "GetPluginSettings", "SetPluginSettings", "RunPluginAction", "ShowPluginPage", "ListPluginEntries", "AddPluginEntry", "UpdatePluginEntry", "RemovePluginEntry", "GetPluginTranslations", "GetSettings", "SetSettings", "GetWorkFolder", "TestWorkFolder", "UseWorkFolderWithoutMount", "ListEngines",
            "GetAccess", "SignInToServer", "SignOutOfServer", "SetServerPassword", "ListApiKeys", "CreateApiKey", "RemoveApiKey",
            "CreateSignInLink", "AddDeviceFiles", "GetDeviceFiles", "GetNextDeviceRange", "SendDeviceRange", "RefuseDeviceFile"
        ];
        Assert.Equal(expected.Order(), operations.Order());
    }

    [Fact]
    public async Task The_openapi_description_is_the_same_wherever_it_is_built()
    {
        var api = Start();

        var document = await api.GetAsync<JsonElement>("/api/openapi/v1.json");

        Assert.DoesNotContain(@"\r", document.GetRawText(), StringComparison.Ordinal);
    }
}

/// <summary>
/// The server's events read over SignalR in the background, so a test can wait for one.
/// </summary>
internal sealed class HubEvents : IAsyncDisposable
{
    private readonly HubConnection _connection;
    private readonly CancellationTokenSource _stop = new();
    private readonly Lock _lock = new();
    private readonly List<NaqelEvent> _events = [];
    private readonly Task _reading;

    private readonly TaskCompletionSource _subscribed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private HubEvents(HubConnection connection)
    {
        _connection = connection;
        var stream = connection.StreamAsync<NaqelEvent?>("Subscribe", _stop.Token);
        _reading = Task.Run(async () =>
        {
            try
            {
                await foreach (var naqelEvent in stream)
                {
                    if (naqelEvent == null)
                    {
                        _subscribed.TrySetResult();
                        continue;
                    }
                    lock (_lock)
                    {
                        _events.Add(naqelEvent);
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // Stopped
            }
        });
    }

    /// <summary>
    /// Subscribes, and returns once the subscription is in place, as the stream's first item, <c>null</c>, says.
    /// </summary>
    public static async Task<HubEvents> SubscribeAsync(ServerFactory server)
    {
        var events = new HubEvents(await server.EventsAsync());
        await events._subscribed.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Assert.Empty(events.Events);
        return events;
    }

    public IReadOnlyList<NaqelEvent> Events
    {
        get
        {
            lock (_lock)
            {
                return [.. _events];
            }
        }
    }

    public async Task<T> WaitForAsync<T>(Func<T, bool> match, string because) where T : NaqelEvent
    {
        T? found = null;
        await Eventually.Async(() => Task.FromResult((found = Events.OfType<T>().FirstOrDefault(match)) != null), because);
        return found!;
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        await _reading;
        await _connection.DisposeAsync();
        _stop.Dispose();
    }
}

internal static class Eventually
{
    public static async Task Async(Func<Task<bool>> condition, string because)
    {
        var token = TestContext.Current.CancellationToken;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        while (!await condition())
        {
            try
            {
                await Task.Delay(20, timeout.Token);
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            {
                Assert.Fail($"Timed out waiting until {because}");
            }
        }
    }
}
