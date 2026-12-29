using System.Text.Json;
using Naqel.Contracts;
using Naqel.Plugins;
using Naqel.Storage;

namespace Naqel.Application.Tests;

/// <summary>
/// The contracts' data as JSON, as the server's API and its clients write it: everything comes back as it was, and
/// events come back as the kind they are.
/// </summary>
public sealed class ContractJsonTests
{
    private static T RoundTrip<T>(T value) => JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value, NaqelJson.Options), NaqelJson.Options)!;

    private static readonly JobInfo Job = new()
    {
        Id = "job-1",
        Reference = new Uri("https://example.test/a.bin"),
        Destination = new Uri("location://downloads/"),
        Engine = "naqel",
        State = JobState.AwaitingResponse,
        Added = new DateTimeOffset(2026, 11, 21, 10, 0, 0, TimeSpan.Zero),
        Progress = new JobSnapshot
        {
            Transferred = 5,
            Total = 10,
            Checked = 3,
            Files = [new JobFile("", "a.bin", 10, 5, Done: false) { Parts = [new JobPart(0, 5, 5, PartState.Done), new JobPart(5, null, 0, PartState.Running)] }]
        },
        Limits = new JobLimits { MaxConnections = 2 },
        WriteMode = WriteMode.Fail,
        Settings = new Dictionary<string, string> { ["quality"] = "720" },
        Labels = new HashSet<string>(["video"]),
        GivenTitle = "A film",
        AddedBy = "Some.Plugin",
        ByRules = true,
        Folder = "films",
        Move = true,
        MovedTo = ["archive", "nas"],
        ContinuedAs = ["next", "another"],
        ContinuedFrom = "before",
        FollowUpProblem = "One\nTwo",
        HasLinkPasswords = true,
        Error = new JobError(TransferErrorKind.Network, "It broke", IsTransient: true) { Key = "errors.broke", Arguments = new Dictionary<string, string> { ["host"] = "a.test" }, RetryDelay = TimeSpan.FromMinutes(90) },
        WaitsUntil = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero)
    };

    // A record compares its lists by reference, so a file is compared apart from its parts
    private static readonly JobPart[] NoParts = [];

    private static IEnumerable<(JobFile File, string Parts)> Shape(IEnumerable<JobFile> files) =>
        files.Select(file => (file with { Parts = NoParts }, string.Join("; ", file.Parts)));

    [Fact]
    public void A_job_comes_back_whole()
    {
        var back = RoundTrip(Job);

        Assert.Equal(Job.Id, back.Id);
        Assert.Equal(Job.Reference, back.Reference);
        Assert.Equal(JobState.AwaitingResponse, back.State);
        Assert.Equal(Shape(Job.Progress.Files), Shape(back.Progress.Files));
        Assert.Equal((5, 10, 3), (back.Progress.Transferred, back.Progress.Total, back.Progress.Checked));
        Assert.Equal(Job.Limits, back.Limits);
        Assert.Equal(WriteMode.Fail, back.WriteMode);
        Assert.Equal("720", Assert.Single(back.Settings).Value);
        Assert.Equal(["video"], back.Labels);
        Assert.Equal(("A film", "A film", "Some.Plugin", true, "films", true), (back.Title, back.GivenTitle, back.AddedBy, back.ByRules, back.Folder, back.Move));
        Assert.Equal((Job.ContinuedFrom, Job.FollowUpProblem, true), (back.ContinuedFrom, back.FollowUpProblem, back.HasLinkPasswords));
        Assert.Equal(Job.MovedTo, back.MovedTo);
        Assert.Equal(Job.ContinuedAs, back.ContinuedAs);

        var links = new JobFileLinks("a/b.bin", "b.bin", [new SourceLink(new Uri("https://example.test/b?key=1%2F2"), IsDirect: true)]);
        var linksBack = RoundTrip(links);
        Assert.Equal((links.Path, links.Name, links.Links[0]), (linksBack.Path, linksBack.Name, Assert.Single(linksBack.Links)));
        Assert.Equal(Job.Error, back.Error);
    }

    [Fact]
    public void A_plugins_kinds_of_entry_and_its_entries_come_back_whole()
    {
        var plugin = new PluginInfo("Naqel.Plugin.Webhook", "Webhook", "0.1.0")
        {
            HasSettings = true,
            SettingGroups = [new SettingGroup("network", "Network") { Description = "How peers are found" }],
            Actions = [new PluginAction("test", "Send a test notification") { Description = "Now", EntryKind = "webhook", Group = "network" }],
            EntryKinds =
            [
                new EntryKind("webhook", "Webhook",
                [
                    new SettingDefinition("authentication", "Authentication", SettingKind.Choice)
                    {
                        Default = "none",
                        Choices = ["none", "bearer"],
                        ChoiceTitles = new Dictionary<string, string> { ["bearer"] = "Bearer token" }
                    },
                    new SettingDefinition("token", "Token", SettingKind.Secret) { Required = true, VisibleWhen = new SettingCondition("authentication", ["bearer"]) }
                ]) { Description = "Gets the transfers" }
            ]
        };
        var entry = new PluginEntryInfo("e1", "webhook", "Home")
        {
            Settings = new Dictionary<string, string> { ["authentication"] = "bearer" },
            Secrets = ["token"]
        };

        var info = RoundTrip(plugin);
        var kind = Assert.Single(info.EntryKinds);
        var back = RoundTrip(entry);
        var request = RoundTrip(new AddPluginEntryRequest("webhook", "Home") { Settings = new Dictionary<string, string> { ["token"] = "t" } });

        Assert.True(info.HasSettings);
        var group = Assert.Single(info.SettingGroups);
        Assert.Equal(("network", "Network", "How peers are found"), (group.Key, group.Title, group.Description));
        var action = Assert.Single(info.Actions);
        Assert.Equal(("test", "Send a test notification", "Now", "webhook", "network"), (action.Key, action.Title, action.Description, action.EntryKind, action.Group));
        var run = RoundTrip(new RunPluginActionRequest { EntryKind = "webhook", EntryId = "e1", Settings = new Dictionary<string, string> { ["url"] = "https://example.com" } });
        Assert.Equal(("webhook", "e1", "https://example.com"), (run.EntryKind, run.EntryId, run.Settings["url"]));
        Assert.Equal("Sent", RoundTrip(new PluginActionResult("Sent")).Message);
        Assert.Equal("seeding", RoundTrip(new SettingDefinition("ratio", "Ratio", SettingKind.Number) { Group = "seeding" }).Group);
        Assert.Equal(("webhook", "Webhook", "Gets the transfers"), (kind.Kind, kind.Title, kind.Description));
        Assert.Equal("Bearer token", kind.Settings[0].ChoiceTitles["bearer"]);
        Assert.Equal(("authentication", "bearer"), (kind.Settings[1].VisibleWhen!.Key, Assert.Single(kind.Settings[1].VisibleWhen!.Values)));
        Assert.Equal(("e1", "webhook", "Home", "bearer", "token"), (back.Id, back.Kind, back.Name, back.Settings["authentication"], Assert.Single(back.Secrets)));
        Assert.Equal(("webhook", "Home", "t"), (request.Kind, request.Name, request.Settings["token"]));
        Assert.Equal("Home", RoundTrip(new UpdatePluginEntryRequest("Home")).Name);
    }

    [Fact]
    public void A_job_to_add_comes_back_with_its_engine_and_its_settings_for_each_engine_and_an_engine_with_those_it_has()
    {
        var request = RoundTrip(new AddJobRequest(new Uri("https://example.com/watch"))
        {
            Resolver = "ytdlp",
            Settings = new Dictionary<string, IReadOnlyDictionary<string, string>> { ["ytdlp"] = new Dictionary<string, string> { ["quality"] = "720" } }
        });
        var engine = RoundTrip(new EngineInfo("ytdlp", "Video")
        {
            Capabilities = new EngineCapabilities { AcceptsAnyLink = true }
        });
        var resolver = RoundTrip(new ResolverInfo("ytdlp", "Video", "ytdlp")
        {
            AcceptsAnyLink = true,
            PluginId = "Naqel.Plugin.YtDlp",
            JobSettings = [new SettingDefinition("quality", "Quality", SettingKind.Choice) { Choices = ["best", "720"] }]
        });
        var response = RoundTrip(new PromptResponse("download") { Values = new Dictionary<string, string> { ["quality"] = "720p" } });

        Assert.Equal(("ytdlp", "720"), (request.Resolver, request.Settings["ytdlp"]["quality"]));
        Assert.True(engine.Capabilities.AcceptsAnyLink);
        Assert.Equal(("ytdlp", true, "Naqel.Plugin.YtDlp"), (resolver.Engine, resolver.AcceptsAnyLink, resolver.PluginId));
        Assert.Equal(["best", "720"], Assert.Single(resolver.JobSettings).Choices);
        var found = RoundTrip(new LinkResolvers(["bittorrent", "real-debrid"], "bittorrent"));
        Assert.Equal(("bittorrent,real-debrid", "bittorrent"), (string.Join(',', found.Names), found.Automatic));
        Assert.Equal("location://downloads/", RoundTrip(new FindResolversRequest([new Uri("magnet:?xt=a")]) { Destination = new Uri("location://downloads/") }).Destination!.OriginalString);
        Assert.Equal(("download", "720p"), (response.Action, response.Values["quality"]));
        Assert.True(RoundTrip(PromptResponse.Declined).IsDeclined);
        Assert.Empty(RoundTrip(new AddJobRequest(new Uri("https://example.com/a"))).Settings);
    }

    [Fact]
    public void What_became_of_jobs_added_together_comes_back_whole()
    {
        var error = new NaqelException(NaqelErrorCode.SignInNeeded, "Sign in first") { Key = "jobs.key", Arguments = new Dictionary<string, string> { ["name"] = "a" }, Service = "video" };

        var results = RoundTrip<IReadOnlyList<AddJobResult>>([new AddJobResult(Job, null), new AddJobResult(null, NaqelError.Of(error))]);

        Assert.Equal(Job.Id, results[0].Job!.Id);
        Assert.Null(results[0].Error);
        Assert.Null(results[1].Job);
        var back = results[1].Error!;
        Assert.Equal((NaqelErrorCode.SignInNeeded, "Sign in first", "jobs.key", "a", "video"), (back.Code, back.Message, back.Key, back.Arguments["name"], back.Service));

        var failure = Assert.Single(RoundTrip<IReadOnlyList<JobFailure>>([new JobFailure("j1", NaqelError.Of(error))]));
        Assert.Equal(("j1", NaqelErrorCode.SignInNeeded, "Sign in first"), (failure.JobId, failure.Error.Code, failure.Error.Message));
    }

    [Theory]
    [InlineData("https://ex*mple.com/a b?c=1#d")]
    [InlineData("http://a..b/x")]
    [InlineData("a.iso")]
    [InlineData("")]
    public void Text_that_isnt_a_link_is_read_as_one_that_isnt_absolute(string text)
    {
        var link = JsonSerializer.Deserialize<AddJobRequest>(JsonSerializer.Serialize(new { reference = text }), NaqelJson.Options)!.Reference;

        Assert.False(link.IsAbsoluteUri);
        Assert.Equal(link, RoundTrip(link));
    }

    [Fact]
    public void Enums_are_written_by_name_and_names_in_camel_case()
    {
        var json = JsonSerializer.Serialize(new AddJobRequest(new Uri("https://example.com/a.iso")) { WriteMode = WriteMode.KeepBoth }, NaqelJson.Options);

        Assert.Contains("\"writeMode\":\"KeepBoth\"", json, StringComparison.Ordinal);
        Assert.Contains("\"reference\":\"https://example.com/a.iso\"", json, StringComparison.Ordinal);
    }

    [Fact]
    public void Every_event_comes_back_as_the_kind_it_is()
    {
        var time = new DateTimeOffset(2026, 11, 21, 10, 0, 0, TimeSpan.Zero);
        var prompt = new PromptInfo("q1", new PromptRequest("prompts.captcha", "Solve it for {site}", new PluginView
        {
            Image = new byte[] { 1, 2, 3 },
            ImageType = "image/png",
            Blocks =
            [
                new FieldsBlock([new SettingDefinition("text", "Text", SettingKind.Text)]),
                new ActionsBlock([new ViewAction("page", "Open the site") { Url = new Uri("https://example.com/") }, new ViewAction("send", "Send") { Kind = ActionKind.Primary }])
            ]
        })
        {
            JobId = "job-1",
            Arguments = new Dictionary<string, string> { ["site"] = "example.com" }
        }, time)
        { PluginId = "Example.Plugin" };
        NaqelEvent[] events =
        [
            new JobChanged { Time = time, Kind = JobEventKind.StateChanged, Job = Job, PreviousState = JobState.Transferring },
            new JobsProgressed { Time = time, Jobs = [new JobProgress("job-1", Job.Progress)] },
            new PromptOpened { Time = time, Prompt = prompt },
            new PromptClosed { Time = time, PromptId = "q1" },
            new LocationsChanged { Time = time },
            new AccountsChanged { Time = time },
            new PluginsChanged { Time = time },
            new EnginesChanged { Time = time },
            new EnginesProgressed { Time = time, Engines = [new EngineFacts("bittorrent", [EngineFact.NumberOf("upload", "Uploading", FactKind.Rate, 1_500)])] },
            new SettingsChanged { Time = time, Settings = new NaqelSettings { MaxActiveJobs = 5, PluginSources = [new PluginSource("Feed", "feed") { Enabled = false }], Scheme = ColorScheme.Dark, Language = "ar", WriteMode = WriteMode.Overwrite, Rules = [new DestinationRule(new Uri("location://media/")) { Folder = "films/{channel}", Sites = ["example.com"], Types = [FileType.Video], Labels = ["films"], Enabled = false }] } }
        ];

        var back = events.Select(RoundTrip).ToList();

        Assert.Equal(events.Select(e => e.GetType()), back.Select(e => e.GetType()));
        Assert.All(back, e => Assert.Equal(time, e.Time));
        var changed = Assert.IsType<JobChanged>(back[0]);
        Assert.Equal(JobState.Transferring, changed.PreviousState);
        Assert.Equal("job-1", changed.Job.Id);
        Assert.Equal(10, Assert.Single(Assert.IsType<JobsProgressed>(back[1]).Jobs).Progress.Total);
        var opened = Assert.IsType<PromptOpened>(back[2]).Prompt;
        Assert.Equal([1, 2, 3], opened.Request.View.Image.ToArray());
        Assert.Equal("job-1", opened.Request.JobId);
        Assert.Equal("text", Assert.Single(Assert.IsType<FieldsBlock>(opened.Request.View.Blocks[0]).Fields).Key);
        Assert.Equal([("page", new Uri("https://example.com/")), ("send", null)], Assert.IsType<ActionsBlock>(opened.Request.View.Blocks[1]).Actions.Select(button => (button.Key, button.Url)));
        Assert.Equal(["send"], opened.Request.Responses.Select(button => button.Key));
        Assert.Equal(("prompts.captcha", "example.com", "Example.Plugin"), (opened.Request.Key, opened.Request.Arguments["site"], opened.PluginId));
        Assert.Equal([new PluginSource("Feed", "feed") { Enabled = false }], Assert.IsType<SettingsChanged>(back[9]).Settings.PluginSources);
        var rule = Assert.Single(Assert.IsType<SettingsChanged>(back[9]).Settings.Rules);
        Assert.Equal(("location://media/", "films/{channel}", "example.com", FileType.Video, "films", false),
            (rule.Destination.AbsoluteUri, rule.Folder, Assert.Single(rule.Sites), Assert.Single(rule.Types), Assert.Single(rule.Labels), rule.Enabled));
        Assert.Equal(ColorScheme.Dark, Assert.IsType<SettingsChanged>(back[9]).Settings.Scheme);
        Assert.Equal(WriteMode.Overwrite, Assert.IsType<SettingsChanged>(back[9]).Settings.WriteMode);
        Assert.Contains("\"scheme\":\"Dark\"", JsonSerializer.Serialize(events[9], NaqelJson.Options), StringComparison.Ordinal);
        Assert.Contains("\"type\":\"job\"", JsonSerializer.Serialize(events[0], NaqelJson.Options), StringComparison.Ordinal);
        Assert.Equal(1_500, Assert.Single(Assert.Single(Assert.IsType<EnginesProgressed>(back[8]).Engines).Facts).Number);
    }

    [Fact]
    public void An_engine_comes_back_with_its_capabilities_and_plugin()
    {
        var engine = new EngineInfo("bittorrent", "BitTorrent") { Capabilities = new() { Pause = true, Seeding = true }, PluginId = "Naqel.Plugin.BitTorrent", Facts = [EngineFact.TextOf("port", "Port", "6881")] };

        var json = JsonSerializer.Serialize(engine, NaqelJson.Options);
        var back = JsonSerializer.Deserialize<EngineInfo>(json, NaqelJson.Options)!;

        Assert.Equal(engine with { Facts = back.Facts }, back);
        Assert.Equal(engine.Facts, back.Facts);
        // A fact's kind reads as a name
        Assert.Contains("\"kind\":\"Text\"", json, StringComparison.Ordinal);
    }

    [Fact]
    public void A_jobs_facts_come_back_with_its_progress()
    {
        var snapshot = new JobSnapshot { Facts = [EngineFact.NumberOf("peers", "Peers", FactKind.Count, 12), EngineFact.NumberOf("ratio", "Ratio", FactKind.Ratio, 0.42)] };

        var back = JsonSerializer.Deserialize<JobSnapshot>(JsonSerializer.Serialize(snapshot, NaqelJson.Options), NaqelJson.Options)!;

        Assert.Equal(snapshot.Facts, back.Facts);
    }

    [Fact]
    public void Requests_and_responses_come_back_whole()
    {
        var add = RoundTrip(new AddJobRequest(new Uri("https://example.test/a.bin")) { Labels = ["x"], Limits = new JobLimits { MaxBytesPerSecond = 10 } });
        var declined = RoundTrip(PromptResponse.Declined);
        var plugin = RoundTrip(new PluginInfo("p", "P", "1.0")
        {
            Category = PluginCategories.Media,
            Status = PluginStatus.Failed,
            Problem = "broken",
            PendingRemoval = true,
            ProblemKey = "plugins.otherContract",
            ProblemArguments = new Dictionary<string, string> { ["built"] = "1" }
        });

        Assert.Equal(["x"], add.Labels);
        Assert.Equal(10, add.Limits!.MaxBytesPerSecond);
        Assert.Null(add.Destination);
        Assert.True(declined.IsDeclined);
        Assert.Equal((PluginStatus.Failed, "media"), (plugin.Status, plugin.Category));
        Assert.True(plugin.PendingRemoval);
        Assert.Equal(("plugins.otherContract", "1"), (plugin.ProblemKey, plugin.ProblemArguments!["built"]));
    }

    [Fact]
    public void Links_come_back_absolute_also_when_made_from_a_local_path()
    {
        var local = new Uri(Path.Combine(Path.GetTempPath(), "in", "a b.txt"));
        var links = RoundTrip(new[] { local, new Uri("location://downloads/movies/"), new Uri("relative/path", UriKind.Relative) });

        Assert.True(links[0].IsAbsoluteUri);
        Assert.Equal(local, links[0]);
        Assert.Equal(local.LocalPath, links[0].LocalPath);
        Assert.Equal(new Uri("location://downloads/movies/"), links[1]);
        Assert.Equal(("relative/path", false), (links[2].OriginalString, links[2].IsAbsoluteUri));
    }

    [Fact]
    public void Speeds_come_back_with_their_times()
    {
        SpeedSample[] speeds = [new(new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero), 1_500_000.5), new(new DateTimeOffset(2026, 1, 2, 3, 4, 7, TimeSpan.Zero), 0)];

        Assert.Equal(speeds, RoundTrip(speeds));
    }

    [Fact]
    public void Uploads_and_archives_and_the_requests_for_them_come_back_whole()
    {
        var archive = new LocationArchive("b2", ["photos/2026", "photos/ä.txt"]);
        Assert.Equal((archive.Id, "photos/2026, photos/ä.txt"), (RoundTrip(archive).Id, string.Join(", ", RoundTrip(archive).Paths)));
        Assert.Equal(archive.Paths, RoundTrip(new CreateArchiveRequest(archive.Paths)).Paths);
        var request = new CreateUploadRequest("photos/2026/beach.jpg", 5_000_000_000) { Mode = WriteMode.KeepBoth };
        var upload = new LocationUpload("a1", request.Path, request.Length) { Written = [new ContentRange(0, 4_500_000_000), new ContentRange(4_600_000_000, 1)], AnyOrder = true };

        var back = RoundTrip(upload);

        Assert.Equal(request, RoundTrip(request));
        Assert.Equal(upload.Written, back.Written);
        Assert.Equal(upload with { Written = back.Written }, back);
    }
}
