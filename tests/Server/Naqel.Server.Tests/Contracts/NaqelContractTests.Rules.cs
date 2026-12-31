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

// The contracts: where transfers go by the rules
public sealed partial class NaqelContractTests
{
    private static Task RulesAsync(INaqel naqel, params DestinationRule[] rules) => Task.Run(async () =>
        await naqel.Settings.SetAsync((await naqel.Settings.GetAsync(Token)) with { DefaultDestination = ToDownloads, Rules = rules }, Token), Token);

    private string[] Saved() => [.. Directory.GetFiles(Downloads, "*", SearchOption.AllDirectories).Select(file => Path.GetRelativePath(Downloads, file).Replace('\\', '/')).Order(StringComparer.Ordinal)];

    [Fact]
    public async Task A_transfer_without_a_destination_goes_where_the_first_rule_for_it_says_once_whats_in_it_is_known()
    {
        var naqel = await StartAsync();
        await FolderAsync(naqel, "downloads", Downloads);
        await RulesAsync(naqel,
            new DestinationRule(ToDownloads) { Labels = ["Work"], Folder = "{label}/{type}" },
            new DestinationRule(ToDownloads) { Types = [FileType.Audio], Folder = "never", Enabled = false },
            new DestinationRule(ToDownloads) { Types = [FileType.Video, FileType.Audio], Folder = "media/{channel}" });
        await using var events = new EventRecorder(naqel);

        async Task<TransferInfo> DoneAsync(string file, Uri? destination = null, params string[] labels)
        {
            var added = await naqel.Transfers.AddAsync(new AddTransferRequest(new Uri(WriteFile("in/" + file, "x"))) { Destination = destination, Labels = labels }, Token);
            await CompletedAsync(naqel, added.Id);
            return await naqel.Transfers.GetAsync(added.Id, Token);
        }
        // Nothing is known of a channel, so there's no folder for it
        var film = await DoneAsync("film.MKV");
        var report = await DoneAsync("report.pdf", destination: null, "work");
        // Nothing for it, and what the user chose beats every rule
        var picture = await DoneAsync("picture.jpg");
        var chosen = await DoneAsync("song.mp3", new Uri("location://downloads/mine/"));

        Assert.Equal(["media/film.MKV", "mine/song.mp3", "picture.jpg", "Work/Documents/report.pdf"], Saved().Order(StringComparer.OrdinalIgnoreCase));
        Assert.Equal(["location://downloads/media/", "location://downloads/Work/Documents/", "location://downloads/", "location://downloads/mine/"],
            new[] { film, report, picture, chosen }.Select(transfer => transfer.Destination.AbsoluteUri));
        Assert.Equal([true, true, true, false], new[] { film, report, picture, chosen }.Select(transfer => transfer.ByRules));
        // The UIs hear of where it goes as the rules say it
        await events.WaitForAsync<TransferChanged>(e => e.Transfer.Id == film.Id && e.Kind == TransferEventKind.DataChanged && e.Transfer.Destination == film.Destination, "it said where it goes");

        // Removed with its files, it's found where the rules had it go
        await naqel.Transfers.RemoveAsync(film.Id, deleteData: true, Token);
        Assert.DoesNotContain("media/film.MKV", Saved());
    }

    [Fact]
    public async Task A_rule_is_for_a_site_with_its_subdomains_and_the_folder_can_name_it()
    {
        var slow = new SlowResolver();
        foreach (var name in new[] { "a.bin", "b.bin", "c.bin" })
        {
            slow.Sources["/" + name] = new SlowSource("x"u8.ToArray(), name, TimeSpan.Zero);
        }
        var naqel = await StartAsync(builtIns: new BuiltInPlugin("test.slow", registry => registry.AddResolver(new TransferResolver { Sources = slow })));
        await FolderAsync(naqel, "downloads", Downloads);
        await RulesAsync(naqel,
            new DestinationRule(ToDownloads) { Sites = ["https://www.Example.com/some/page"], Folder = "{site}" },
            new DestinationRule(new Uri("location://downloads/rest")) { Folder = "{site}/{year}" });

        foreach (var link in new[] { "files.example.com/a.bin", "example.com/b.bin", "notexample.com/c.bin" })
        {
            await CompletedAsync(naqel, (await naqel.Transfers.AddAsync(new AddTransferRequest(new Uri("slow://" + link)), Token)).Id);
        }

        Assert.Equal(["example.com"], (await naqel.Settings.GetAsync(Token)).Rules[0].Sites);
        Assert.Equal(["example.com/a.bin", "example.com/b.bin", $"rest/notexample.com/{DateTimeOffset.Now.Year}/c.bin"], Saved());
    }

    [Fact]
    public async Task A_rule_is_for_a_location_transfers_read_from_and_for_a_type()
    {
        var slow = new SlowResolver();
        slow.Sources["/a.bin"] = new SlowSource("x"u8.ToArray(), "a.bin", TimeSpan.Zero);
        var naqel = await StartAsync(builtIns: new BuiltInPlugin("test.slow", registry => registry.AddResolver(new TransferResolver { Sources = slow })));
        await FolderAsync(naqel, "downloads", Downloads);
        foreach (var name in new[] { "nas", "media" })
        {
            await FolderAsync(naqel, name, Path.GetDirectoryName(WriteFile($"{name}/{name}.txt", "x"))!);
        }
        await RulesAsync(naqel,
            new DestinationRule(ToDownloads) { Locations = ["nas"], Sites = ["example.com"], Folder = "from" },
            new DestinationRule(ToDownloads) { TransferTypes = [TransferType.Copy], Folder = "copied" },
            new DestinationRule(ToDownloads) { TransferTypes = [TransferType.Upload], Folder = "never" });

        foreach (var source in new[] { "location://nas/nas.txt", "location://media/media.txt", "slow://example.com/a.bin", "slow://other.test/a.bin" })
        {
            await CompletedAsync(naqel, (await naqel.Transfers.AddAsync(new AddTransferRequest(new Uri(source)), Token)).Id);
        }

        Assert.Equal(["a.bin", "copied/media.txt", "from/a.bin", "from/nas.txt"], Saved());
        Assert.Equal("transfers.noSuchLocation", await KeyOfAsync(() => RulesAsync(naqel, new DestinationRule(ToDownloads) { Locations = ["gone"] })));
        Assert.Equal("transfers.noSuchLocation", await KeyOfAsync(() => RulesAsync(naqel, new DestinationRule(ToDownloads) { Locations = ["not a name"] })));
        Assert.Equal("settings.ruleTransferType", await KeyOfAsync(() => RulesAsync(naqel, new DestinationRule(ToDownloads) { TransferTypes = [TransferType.Move] })));
    }

    [Fact]
    public async Task Rules_are_checked_before_theyre_kept_and_stay_when_their_location_is_gone()
    {
        var naqel = await StartAsync();
        await FolderAsync(naqel, "downloads", Downloads);
        await FolderAsync(naqel, "media", Path.Combine(_temp, "media"));
        var media = new Uri("location://media/");

        Assert.Equal("settings.ruleFolder", await KeyOfAsync(() => RulesAsync(naqel, new DestinationRule(media) { Folder = "a/../b" })));
        Assert.Equal("settings.ruleName", await KeyOfAsync(() => RulesAsync(naqel, new DestinationRule(media) { Folder = "{nothing}" })));
        Assert.Equal("settings.ruleSite", await KeyOfAsync(() => RulesAsync(naqel, new DestinationRule(media) { Sites = ["not a site"] })));
        Assert.Equal("transfers.noSuchLocation", await KeyOfAsync(() => RulesAsync(naqel, new DestinationRule(new Uri("location://nowhere/")))));
        Assert.Empty((await naqel.Settings.GetAsync(Token)).Rules);

        await RulesAsync(naqel, new DestinationRule(new Uri("location://media/all")) { Folder = " films / {title}/ ", Types = [FileType.Video, FileType.Video], Labels = [" a ", "A", ""] });
        await StopAsync(naqel);
        naqel = await StartAsync();
        var rule = Assert.Single((await naqel.Settings.GetAsync(Token)).Rules);
        Assert.Equal((new Uri("location://media/all/"), "films/{title}"), (rule.Destination, rule.Folder));
        Assert.Equal([FileType.Video], rule.Types);
        Assert.Equal(["a"], rule.Labels);

        // Its location gone, other settings still change, and it can still be turned off
        await naqel.Locations.RemoveAsync("media", Token);
        await RulesAsync(naqel, rule);
        await RulesAsync(naqel, rule with { Enabled = false });
        Assert.False(Assert.Single((await naqel.Settings.GetAsync(Token)).Rules).Enabled);
    }

    [Theory]
    [InlineData("a.mkv", FileType.Video)]
    [InlineData("A.FLAC", FileType.Audio)]
    [InlineData("disk.iso", FileType.Program)]
    [InlineData("big.r01", FileType.Archive)]
    public void A_file_is_what_its_name_says(string name, FileType type) => Assert.Equal(type, FileTypes.Of(name));

    [Fact]
    public void Several_files_are_what_most_of_them_is_by_size()
    {
        Assert.Equal(FileType.Video, FileTypes.Of([new ContentFile("a.nfo", 1), new ContentFile("b.jpg", 10), new ContentFile("c.srt", 1), new ContentFile("film.mkv", 1_000)]));
        Assert.Equal(FileType.Picture, FileTypes.Of([new ContentFile("a.jpg", null), new ContentFile("b.jpg", null), new ContentFile("film.mkv", null)]));
        Assert.Null(FileTypes.Of([]));
    }
}
