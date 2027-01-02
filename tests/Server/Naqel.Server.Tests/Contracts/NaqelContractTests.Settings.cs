using System.Collections.Concurrent;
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

// The contracts: the settings, errors and what survives a restart
public sealed partial class NaqelContractTests
{
    [Fact]
    public async Task A_scheme_is_one_there_is()
    {
        var naqel = await StartAsync();

        Assert.Equal(NaqelErrorCode.InvalidArgument, await CodeOfAsync(() => naqel.Settings.SetAsync(new NaqelSettings { Scheme = (ColorScheme)7 }, Token)));
        Assert.Equal(ColorScheme.Light, (await naqel.Settings.SetAsync(new NaqelSettings { Scheme = ColorScheme.Light }, Token)).Scheme);
        Assert.Equal(ColorScheme.Light, (await naqel.Settings.GetAsync(Token)).Scheme);
    }

    [Fact]
    public async Task An_error_names_its_message_and_what_it_says_so_a_ui_can_word_it()
    {
        var naqel = await StartAsync();

        var missing = await Assert.ThrowsAsync<NaqelException>(() => naqel.Locations.RemoveAsync("nowhere", Token));
        var invalid = await Assert.ThrowsAsync<NaqelException>(() => naqel.Settings.SetAsync(new NaqelSettings { MaxActiveTransfers = 0 }, Token));

        Assert.Equal("settings.negativeLimit", await KeyOfAsync(() => naqel.Settings.SetAsync(new NaqelSettings { MaxActiveTransfersPerHost = -1 }, Token)));

        // The same in-process and through the server's API, with the English for anyone without the catalog
        Assert.Equal((NaqelErrorCode.NotFound, "locations.notFound", "nowhere"), (missing.Code, missing.Key, missing.Arguments["name"]));
        Assert.Equal("Location nowhere doesn't exist", missing.Message);
        Assert.Equal(("settings.maxActiveTransfers", 0), (invalid.Key, invalid.Arguments.Count));
    }

    [Theory]
    [InlineData("")]
    [InlineData("e")]
    [InlineData("EN")]
    [InlineData("english")]
    public async Task A_language_is_a_language_tag_or_none(string language)
    {
        var naqel = await StartAsync();

        Assert.Equal(NaqelErrorCode.InvalidArgument, await CodeOfAsync(() => naqel.Settings.SetAsync(new NaqelSettings { Language = language }, Token)));
        Assert.Equal("de-AT", (await naqel.Settings.SetAsync(new NaqelSettings { Language = "de-AT" }, Token)).Language);
        Assert.Null((await naqel.Settings.SetAsync(new NaqelSettings { Language = null }, Token)).Language);
    }

    [Fact]
    public async Task Links_over_http_are_downloaded_with_no_plugin_and_the_user_agent_set_from_the_next_request_on()
    {
        _web = new FakeWeb(request => FakeWeb.File(request, "hello"));
        var naqel = await StartAsync();
        await FolderAsync(naqel, "downloads", Downloads);
        async Task<string?> SentWithAsync(string name)
        {
            var transfer = await naqel.Transfers.AddAsync(new AddTransferRequest(new Uri($"https://files.test/{name}")) { Destination = ToDownloads }, Token);
            await CompletedAsync(naqel, transfer.Id);
            Assert.Equal("hello", await File.ReadAllTextAsync(Path.Combine(Downloads, name), Token));
            return Assert.Single(_web.Requests.Where(request => request.Link.EndsWith(name, StringComparison.Ordinal)).Select(request => request.UserAgent).Distinct());
        }

        Assert.StartsWith("Naqel", await SentWithAsync("a.txt"), StringComparison.Ordinal);
        Assert.Equal("Mine/1.0", (await naqel.Settings.SetAsync(new NaqelSettings { UserAgent = " Mine/1.0 " }, Token)).UserAgent);
        Assert.Equal("Mine/1.0", await SentWithAsync("b.txt"));
        // Nothing typed is Naqel's own again, and what no request can carry is refused
        Assert.Null((await naqel.Settings.SetAsync(new NaqelSettings { UserAgent = " " }, Token)).UserAgent);
        Assert.Equal("settings.userAgent", await KeyOfAsync(() => naqel.Settings.SetAsync(new NaqelSettings { UserAgent = "Mine\r\nCookie: a" }, Token)));
    }

    [Fact]
    public async Task Transfers_locations_and_settings_survive_a_restart()
    {
        var naqel = await StartAsync();
        await FolderAsync(naqel, "downloads", Downloads);
        // Files another engine takes continue with it unless the user says otherwise
        Assert.True((await naqel.Settings.GetAsync(Token)).StartFollowUps);
        // Reading what's saved back takes its time, so only a user who wants it has it
        Assert.False((await naqel.Settings.GetAsync(Token)).CheckSavedFiles);
        // The UI's look is the same wherever it's shown: as the system is, until it's chosen
        var defaults = await naqel.Settings.GetAsync(Token);
        Assert.Equal((ColorScheme.System, (string?)null), (defaults.Scheme, defaults.Language));
        // A file that's there is kept, the new one beside it, until the user says otherwise
        Assert.Equal(TransferWriteMode.KeepBoth, defaults.WriteMode);
        var settings = new NaqelSettings
        {
            MaxActiveTransfers = 5,
            MaxActiveTransfersPerHost = 2,
            MaxBytesPerSecond = 1_000_000,
            DefaultDestination = ToDownloads,
            PluginSources = [new PluginSource("Test feed", "https://feed.test/v3/index.json"), new PluginSource("Packages", "/srv/packages") { Enabled = false }],
            PluginsOffered = true,
            StartFollowUps = false,
            CheckSavedFiles = true,
            WriteMode = TransferWriteMode.Overwrite,
            UserAgent = "Mine/1.0 (Naqel)",
            Scheme = ColorScheme.Dark,
            Language = "ar",
        };
        await naqel.Settings.SetAsync(settings, Token);
        var transfer = await naqel.Transfers.AddAsync(new AddTransferRequest(new Uri(WriteFile("in/a.txt", "hello"))) { Labels = ["kept"] }, Token);
        await CompletedAsync(naqel, transfer.Id);
        await StopAsync(naqel);

        var again = await StartAsync();

        var kept = Assert.Single(await again.Transfers.ListAsync(Token));
        Assert.Equal(transfer.Id, kept.Id);
        Assert.Equal(TransferStatus.Completed, kept.State);
        Assert.Equal(["kept"], kept.Labels);
        Assert.Equal(TransferWriteMode.Overwrite, kept.WriteMode);
        var location = Assert.Single(await again.Locations.ListAsync(Token));
        Assert.True(location.Available);
        Assert.Equal(Downloads, location.Settings["path"]);
        var back = await again.Settings.GetAsync(Token);
        Assert.Equal(settings with { PluginSources = back.PluginSources, Rules = back.Rules, ResolverOrder = back.ResolverOrder }, back);
        Assert.Equal(settings.PluginSources, back.PluginSources);
        Assert.True(File.Exists(Path.Combine(Data, "naqel.db")));
    }

    [Fact]
    public async Task A_password_in_a_link_of_the_settings_is_kept_encrypted()
    {
        var naqel = await StartAsync();
        var settings = (await naqel.Settings.GetAsync(Token)) with
        {
            DefaultDestination = new Uri("https://me:default-secret@files.test/in/"),
            Rules = [new DestinationRule(new Uri("https://me:rule-secret@files.test/films/")) { Sites = ["films.test"] }],
            PluginSources = [new PluginSource("Mine", "https://me:feed-secret@feed.test/v3/index.json")]
        };
        await naqel.Settings.SetAsync(settings, Token);

        Assert.DoesNotContain(await KeptSettingsAsync(), value => value.Contains("secret", StringComparison.Ordinal));
        await StopAsync(naqel);
        naqel = await StartAsync();
        var back = await naqel.Settings.GetAsync(Token);
        Assert.Equal("https://files.test/in/", back.DefaultDestination?.OriginalString);

        // Without one it's kept as the others are, which don't need the keys
        await naqel.Settings.SetAsync(back with { DefaultDestination = new Uri("https://files.test/other/") }, Token);
        Assert.Contains("https://files.test/other/", await KeptSettingsAsync());
    }

    [Fact]
    public async Task A_password_in_a_link_of_the_settings_is_never_given_out_and_stays_until_the_link_changes()
    {
        var used = new ConcurrentQueue<string>();
        var naqel = await StartAsync(builtIns: new BuiltInPlugin("test.upload", registry => registry.AddResolver(new TransferResolver { Targets = new NotingTargets(used), Role = ResolverRole.Protocol })));
        await using var events = new EventRecorder(naqel);
        var file = new Uri(WriteFile("in/a.txt", "hello"));
        DestinationRule Rule(string signIn, string label) => new(new Uri($"upload://{signIn}files.test/films/")) { Labels = [label] };
        var settings = (await naqel.Settings.GetAsync(Token)) with
        {
            DefaultDestination = new Uri("upload://me:default-secret@files.test/in/"),
            Rules = [Rule("me:first-secret@", "first"), Rule("me:second-secret@", "second")],
            PluginSources = [new PluginSource("Mine", "http://me:feed-secret@127.0.0.1:1/index.json")]
        };

        var answered = await naqel.Settings.SetAsync(settings, Token);
        var told = await events.WaitForAsync<SettingsChanged>(_ => true, "the settings changed");
        var given = await naqel.Settings.GetAsync(Token);
        Assert.All(new[] { answered, told.Settings, given }, each => Assert.DoesNotContain("secret", JsonSerializer.Serialize(each, NaqelJson.Options), StringComparison.Ordinal));

        // But that there's one is said, whatever who sets them says
        Assert.Equal((true, true, true), (given.DefaultDestinationHasPassword, given.Rules.All(rule => rule.HasPassword), given.PluginSources.Single().HasPassword));

        // Saved as they came, in another order, and with a rule changed
        await naqel.Settings.SetAsync(given with { MaxActiveTransfers = 7, Rules = [given.Rules[1], given.Rules[0] with { Labels = ["other"] }] }, Token);
        // As the web UI sends it, which names the default one
        await UsesAsync(new AddTransferRequest(file) { Destination = given.DefaultDestination }, "me:default-secret");
        await UsesAsync(new AddTransferRequest(file) { Labels = ["second"] }, "me:second-secret");
        await UsesAsync(new AddTransferRequest(file) { Labels = ["other"] }, "me:first-secret");

        // Another link isn't who the password is for
        var other = await naqel.Settings.SetAsync(given with { DefaultDestination = new Uri("upload://other.test/in/"), Rules = [], PluginSources = [new PluginSource("Other", "https://feed.test/") { HasPassword = true }] }, Token);
        Assert.Equal((false, false), (other.DefaultDestinationHasPassword, other.PluginSources.Single().HasPassword));
        await UsesAsync(new AddTransferRequest(file), "");

        async Task UsesAsync(AddTransferRequest request, string signIn)
        {
            await naqel.Transfers.AddAsync(request, Token);
            string? got = null;
            await Eventually.Async(() => used.TryDequeue(out got), "the transfer looked for where it goes");
            Assert.Equal(signIn, got);
            used.Clear();
        }
    }

    // Notes who a transfer signs in as where it saves to
    private sealed class NotingTargets(ConcurrentQueue<string> used) : ITargetResolver
    {
        public bool CanResolve(Uri destination) => destination.Scheme == "upload";

        public ValueTask<ITransferTarget> ResolveAsync(Uri destination, string relativePath, SourceInfo? info, ResolveContext context, CancellationToken cancellationToken)
        {
            used.Enqueue(destination.UserInfo);
            throw new TransferException("Uploads aren't real here", TransferErrorKind.Unsupported);
        }
    }

    private async Task<List<string>> KeptSettingsAsync()
    {
        await using var connection = new SqliteConnection($"Data Source={Path.Combine(Data, "naqel.db")};Pooling=False");
        await connection.OpenAsync(Token);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Value FROM Settings WHERE Scope = 'naqel'";
        await using var reader = await command.ExecuteReaderAsync(Token);
        var values = new List<string>();
        while (await reader.ReadAsync(Token))
        {
            values.Add(reader.GetString(0));
        }
        return values;
    }

    // The database refuses a setting of this key, as when its disk is full halfway
    private async Task RefuseAsync(string key)
    {
        await using var connection = new SqliteConnection($"Data Source={Path.Combine(Data, "naqel.db")};Pooling=False");
        await connection.OpenAsync(Token);
        await using var command = connection.CreateCommand();
        command.CommandText = $"""
            CREATE TRIGGER RefuseNew BEFORE INSERT ON Settings WHEN NEW.Key = '{key}' BEGIN SELECT RAISE(ABORT, 'refused'); END;
            CREATE TRIGGER RefuseOld BEFORE UPDATE ON Settings WHEN NEW.Key = '{key}' BEGIN SELECT RAISE(ABORT, 'refused'); END;
            """;
        await command.ExecuteNonQueryAsync(Token);
    }

    [Fact]
    public async Task Settings_that_cant_be_saved_change_nothing()
    {
        InstallTestPlugin();
        var naqel = await StartAsync();
        await FolderAsync(naqel, "downloads", Downloads);
        await naqel.Settings.SetAsync(new NaqelSettings { MaxActiveTransfers = 1, WriteMode = TransferWriteMode.Fail }, Token);
        var before = await naqel.Settings.GetAsync(Token);
        await naqel.Transfers.AddAsync(new AddTransferRequest(new Uri("idle:one")) { Destination = ToDownloads }, Token);
        var waiting = await naqel.Transfers.AddAsync(new AddTransferRequest(new Uri("idle:two")) { Destination = ToDownloads }, Token);
        // The last of them
        await RefuseAsync("scheme");

        await Assert.ThrowsAnyAsync<Exception>(() => naqel.Settings.SetAsync(before with { MaxActiveTransfers = 5, WriteMode = TransferWriteMode.Overwrite, Scheme = ColorScheme.Dark }, Token));

        var after = await naqel.Settings.GetAsync(Token);
        Assert.Equal((1, TransferWriteMode.Fail), (after.MaxActiveTransfers, after.WriteMode));
        // Nor does Naqel do as the new ones say
        await Task.Delay(100, Token);
        Assert.Equal(TransferStatus.Queued, (await naqel.Transfers.GetAsync(waiting.Id, Token)).State);
        // Or has any of them when it starts next
        await StopAsync(naqel);
        after = await (await StartAsync()).Settings.GetAsync(Token);
        Assert.Equal((1, TransferWriteMode.Fail, ColorScheme.System), (after.MaxActiveTransfers, after.WriteMode, after.Scheme));
    }

    [Fact]
    public async Task The_first_start_makes_its_folder_the_default_location_once()
    {
        var folder = Path.Combine(_temp, "my files");
        var naqel = await StartAsync(defaultLocation: folder);

        var location = Assert.Single(await naqel.Locations.ListAsync(Token));
        var settings = await naqel.Settings.GetAsync(Token);
        await naqel.Locations.RemoveAsync("files", Token);
        await StopAsync(naqel);
        naqel = await StartAsync(defaultLocation: folder);

        Assert.Equal(("files", NaqelApp.FolderKind, true), (location.Name, location.Kind, location.Available));
        Assert.Equal(Path.GetFullPath(folder), location.Settings["path"]);
        Assert.True(Directory.Exists(folder));
        Assert.Equal(new Uri("location://files/"), settings.DefaultDestination);
        Assert.Empty(await naqel.Locations.ListAsync(Token));
    }

    [Fact]
    public async Task Settings_are_checked_take_effect_and_are_announced()
    {
        var naqel = await StartAsync();
        await using var events = new EventRecorder(naqel);

        Assert.Equal(NaqelErrorCode.InvalidArgument, await CodeOfAsync(() => naqel.Settings.SetAsync(new NaqelSettings { MaxActiveTransfers = 0 }, Token)));
        Assert.Equal(NaqelErrorCode.InvalidArgument, await CodeOfAsync(() => naqel.Settings.SetAsync(new NaqelSettings { MaxBytesPerSecond = -1 }, Token)));
        Assert.Equal(NaqelErrorCode.InvalidArgument, await CodeOfAsync(() => naqel.Settings.SetAsync(new NaqelSettings { PluginSources = [new PluginSource("Empty", " ")] }, Token)));
        Assert.Equal(NaqelErrorCode.InvalidArgument, await CodeOfAsync(() => naqel.Settings.SetAsync(new NaqelSettings { PluginSources = [new PluginSource(" ", "/srv/feed")] }, Token)));
        Assert.Equal(NaqelErrorCode.InvalidArgument, await CodeOfAsync(() => naqel.Settings.SetAsync(new NaqelSettings { PluginSources = [new PluginSource("One", "/srv/feed"), new PluginSource("Two", "/srv/feed ")] }, Token)));
        Assert.Equal(NaqelErrorCode.InvalidArgument, await CodeOfAsync(() => naqel.Settings.SetAsync(new NaqelSettings { DefaultDestination = new Uri("location://nowhere/") }, Token)));

        var set = await naqel.Settings.SetAsync(new NaqelSettings { MaxActiveTransfers = 1, CheckSavedFiles = true }, Token);

        Assert.Equal((1, true), (set.MaxActiveTransfers, set.CheckSavedFiles));
        Assert.Equal((1, true), (AppOf(naqel).Manager.MaxActiveTransfers, AppOf(naqel).Manager.CheckSavedFiles));
        Assert.Equal(1, (await events.WaitForAsync<SettingsChanged>(_ => true, "the settings changed")).Settings.MaxActiveTransfers);
        var info = await naqel.GetInfoAsync(Token);
        Assert.Equal(("1.2.3-test", true), (info.Version, info.LocalFiles));
        Assert.Equal([NaqelContract.Version], info.ContractVersions);
    }
}
