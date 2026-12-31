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

    private static readonly TransferInfo Transfer = new()
    {
        Id = "transfer-1",
        Source = new Uri("https://example.test/a.bin"),
        Destination = new Uri("location://downloads/"),
        Engine = "naqel",
        State = TransferStatus.AwaitingResponse,
        Added = new DateTimeOffset(2026, 11, 21, 10, 0, 0, TimeSpan.Zero),
        Progress = new TransferSnapshot
        {
            Transferred = 5,
            Total = 10,
            Checked = 3,
            Files = [new TransferFile("", "a.bin", 10, 5, Done: false) { Parts = [new TransferPart(0, 5, 5, PartState.Done), new TransferPart(5, null, 0, PartState.Running)] }]
        },
        Limits = new TransferLimits { MaxConnections = 2 },
        WriteMode = TransferWriteMode.Fail,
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
        Error = new TransferError(TransferErrorKind.Network, "It broke", IsTransient: true) { Key = "errors.broke", Arguments = new Dictionary<string, string> { ["host"] = "a.test" }, RetryDelay = TimeSpan.FromMinutes(90) },
        WaitsUntil = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero)
    };

    // A record compares its lists by reference, so a file is compared apart from its parts
    private static readonly TransferPart[] NoParts = [];

    private static IEnumerable<(TransferFile File, string Parts)> Shape(IEnumerable<TransferFile> files) =>
        files.Select(file => (file with { Parts = NoParts }, string.Join("; ", file.Parts)));

    [Fact]
    public void A_transfer_comes_back_whole()
    {
        var back = RoundTrip(Transfer);

        Assert.Equal(Transfer.Id, back.Id);
        Assert.Equal(Transfer.Source, back.Source);
        Assert.Equal(TransferStatus.AwaitingResponse, back.State);
        Assert.Equal(Shape(Transfer.Progress.Files), Shape(back.Progress.Files));
        Assert.Equal((5, 10, 3), (back.Progress.Transferred, back.Progress.Total, back.Progress.Checked));
        Assert.Equal(Transfer.Limits, back.Limits);
        Assert.Equal(TransferWriteMode.Fail, back.WriteMode);
        Assert.Equal("720", Assert.Single(back.Settings).Value);
        Assert.Equal(["video"], back.Labels);
        Assert.Equal(("A film", "A film", "Some.Plugin", true, "films", true), (back.Title, back.GivenTitle, back.AddedBy, back.ByRules, back.Folder, back.Move));
        Assert.Equal((Transfer.ContinuedFrom, Transfer.FollowUpProblem, true), (back.ContinuedFrom, back.FollowUpProblem, back.HasLinkPasswords));
        Assert.Equal(Transfer.MovedTo, back.MovedTo);
        Assert.Equal(Transfer.ContinuedAs, back.ContinuedAs);

        var links = new TransferFileLinks("a/b.bin", "b.bin", [new SourceLink(new Uri("https://example.test/b?key=1%2F2"), IsDirect: true)]);
        var linksBack = RoundTrip(links);
        Assert.Equal((links.Path, links.Name, links.Links[0]), (linksBack.Path, linksBack.Name, Assert.Single(linksBack.Links)));
        Assert.Equal(Transfer.Error, back.Error);
    }

    [Theory]
    [InlineData("https://ex*mple.com/a b?c=1#d")]
    [InlineData("http://a..b/x")]
    [InlineData("a.iso")]
    [InlineData("")]
    public void Text_that_isnt_a_link_is_read_as_one_that_isnt_absolute(string text)
    {
        var link = JsonSerializer.Deserialize<AddTransferRequest>(JsonSerializer.Serialize(new { source = text }), NaqelJson.Options)!.Source;

        Assert.False(link.IsAbsoluteUri);
        Assert.Equal(link, RoundTrip(link));
    }

    [Fact]
    public void Enums_are_written_by_name_and_names_in_camel_case()
    {
        var json = JsonSerializer.Serialize(new AddTransferRequest(new Uri("https://example.com/a.iso")) { WriteMode = TransferWriteMode.KeepBoth }, NaqelJson.Options);

        Assert.Contains("\"writeMode\":\"KeepBoth\"", json, StringComparison.Ordinal);
        Assert.Contains("\"source\":\"https://example.com/a.iso\"", json, StringComparison.Ordinal);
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
            TransferId = "transfer-1",
            Arguments = new Dictionary<string, string> { ["site"] = "example.com" }
        }, time)
        { PluginId = "Example.Plugin" };
        NaqelEvent[] events =
        [
            new TransferChanged { Time = time, Kind = TransferEventKind.StateChanged, Transfer = Transfer, PreviousState = TransferStatus.Transferring },
            new TransfersProgressed { Time = time, Transfers = [new TransferReport("transfer-1", Transfer.Progress)] },
            new PromptOpened { Time = time, Prompt = prompt },
            new PromptClosed { Time = time, PromptId = "q1" },
            new LocationsChanged { Time = time },
            new AccountsChanged { Time = time },
            new PluginsChanged { Time = time },
            new EnginesChanged { Time = time },
            new EnginesProgressed { Time = time, Engines = [new EngineFacts("bittorrent", [Fact.NumberOf("upload", "Uploading", FactKind.Rate, 1_500)])] },
            new SettingsChanged { Time = time, Settings = new NaqelSettings { MaxActiveTransfers = 5, PluginSources = [new PluginSource("Feed", "feed") { Enabled = false }], Scheme = ColorScheme.Dark, Language = "ar", WriteMode = TransferWriteMode.Overwrite, Rules = [new DestinationRule(new Uri("location://media/")) { Folder = "films/{channel}", Sites = ["example.com"], Locations = ["nas"], TransferTypes = [TransferType.Copy], Types = [FileType.Video], Labels = ["films"], Enabled = false }] } }
        ];

        var back = events.Select(RoundTrip).ToList();

        Assert.Equal(events.Select(e => e.GetType()), back.Select(e => e.GetType()));
        Assert.All(back, e => Assert.Equal(time, e.Time));
        var changed = Assert.IsType<TransferChanged>(back[0]);
        Assert.Equal(TransferStatus.Transferring, changed.PreviousState);
        Assert.Equal("transfer-1", changed.Transfer.Id);
        Assert.Equal(10, Assert.Single(Assert.IsType<TransfersProgressed>(back[1]).Transfers).Progress.Total);
        var opened = Assert.IsType<PromptOpened>(back[2]).Prompt;
        Assert.Equal([1, 2, 3], opened.Request.View.Image.ToArray());
        Assert.Equal("transfer-1", opened.Request.TransferId);
        Assert.Equal("text", Assert.Single(Assert.IsType<FieldsBlock>(opened.Request.View.Blocks[0]).Fields).Key);
        Assert.Equal([("page", new Uri("https://example.com/")), ("send", null)], Assert.IsType<ActionsBlock>(opened.Request.View.Blocks[1]).Actions.Select(button => (button.Key, button.Url)));
        Assert.Equal(["send"], opened.Request.Responses.Select(button => button.Key));
        Assert.Equal(("prompts.captcha", "example.com", "Example.Plugin"), (opened.Request.Key, opened.Request.Arguments["site"], opened.PluginId));
        Assert.Equal([new PluginSource("Feed", "feed") { Enabled = false }], Assert.IsType<SettingsChanged>(back[9]).Settings.PluginSources);
        var rule = Assert.Single(Assert.IsType<SettingsChanged>(back[9]).Settings.Rules);
        Assert.Equal(("location://media/", "films/{channel}", "example.com", "nas", TransferType.Copy, FileType.Video, "films", false),
            (rule.Destination.AbsoluteUri, rule.Folder, Assert.Single(rule.Sites), Assert.Single(rule.Locations), Assert.Single(rule.TransferTypes), Assert.Single(rule.Types), Assert.Single(rule.Labels), rule.Enabled));
        Assert.Equal(ColorScheme.Dark, Assert.IsType<SettingsChanged>(back[9]).Settings.Scheme);
        Assert.Equal(TransferWriteMode.Overwrite, Assert.IsType<SettingsChanged>(back[9]).Settings.WriteMode);
        Assert.Contains("\"scheme\":\"Dark\"", JsonSerializer.Serialize(events[9], NaqelJson.Options), StringComparison.Ordinal);
        Assert.Contains("\"type\":\"transfer\"", JsonSerializer.Serialize(events[0], NaqelJson.Options), StringComparison.Ordinal);
        Assert.Equal(1_500, Assert.Single(Assert.Single(Assert.IsType<EnginesProgressed>(back[8]).Engines).Facts).Number);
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
}
