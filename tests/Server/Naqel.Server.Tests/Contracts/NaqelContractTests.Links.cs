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

// The contracts: which engine and resolver a link goes to, and what New is told of it before
public sealed partial class NaqelContractTests
{
    // Takes the links the test plugin's engine fails at
    private sealed class FaultySchemeResolver : ISourceResolver
    {
        public bool CanResolve(Uri reference) => reference.Scheme == "faulty";

        public async IAsyncEnumerable<Resolved> ResolveAsync(Uri reference, ResolveContext context, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
        {
            await Task.CompletedTask;
            yield break;
        }
    }

    [Fact]
    public async Task A_transfer_runs_on_the_engine_chosen_with_that_engines_own_settings()
    {
        InstallTestPlugin();
        var naqel = await StartAsync();
        await FolderAsync(naqel, "downloads", Downloads);
        var file = new Uri(WriteFile("in/a.txt", "content"));
        Dictionary<string, IReadOnlyDictionary<string, string>> settings = new()
        {
            ["idle-naqel.testplugin"] = new Dictionary<string, string> { ["pace"] = "slow" }
        };

        // Naqel's own takes the file, with no settings of its own, and the idle engine, which can be chosen for any link,
        // when it's chosen, with its own
        var direct = await naqel.Transfers.AddAsync(new AddTransferRequest(file) { Destination = ToDownloads, Settings = settings }, Token);
        var idle = await naqel.Transfers.AddAsync(new AddTransferRequest(file) { Destination = ToDownloads, Resolver = "idle-naqel.testplugin", Settings = settings }, Token);
        Assert.Equal(("naqel", 0), (direct.Engine, direct.Settings.Count));
        Assert.Equal(("idle-naqel.testplugin", "slow"), (idle.Engine, idle.Settings["pace"]));
        Assert.Equal("slow", (await naqel.Transfers.GetAsync(idle.Id, Token)).Settings["pace"]);
        Assert.Equal(("naqel", "idle-naqel.testplugin"), (direct.Resolver, idle.Resolver));
        var resolver = Assert.Single(await naqel.Resolvers.ListAsync(Token), resolver => resolver.Name == "idle-naqel.testplugin");
        Assert.True(resolver.AcceptsAnyLink);
        Assert.Equal([("pace", "Slowly"), ("parts", null)], resolver.TransferSettings.Select(setting => (setting.Key, setting.ChoiceTitles.GetValueOrDefault("slow"))));

        // An engine that isn't there, one that doesn't take the link, and settings it doesn't have are refused
        Assert.Equal("transfers.noSuchResolver", await KeyOfAsync(() => naqel.Transfers.AddAsync(new AddTransferRequest(file) { Destination = ToDownloads, Resolver = "nothing" }, Token)));
        var notHandled = await Assert.ThrowsAsync<NaqelException>(() => naqel.Transfers.AddAsync(new AddTransferRequest(new Uri("idle:x")) { Destination = ToDownloads, Resolver = "naqel" }, Token));
        Assert.Equal((NaqelErrorCode.UnsupportedLink, "transfers.resolverDoesntTake"), (notHandled.Code, notHandled.Key));
        Assert.Equal("settings.choice", await KeyOfAsync(() => naqel.Transfers.AddAsync(new AddTransferRequest(file)
        {
            Destination = ToDownloads,
            Resolver = "idle-naqel.testplugin",
            Settings = new Dictionary<string, IReadOnlyDictionary<string, string>> { ["idle-naqel.testplugin"] = new Dictionary<string, string> { ["pace"] = "sideways" } }
        }, Token)));
        Assert.Equal("settings.unknown", await KeyOfAsync(() => naqel.Transfers.AddAsync(new AddTransferRequest(file)
        {
            Destination = ToDownloads,
            Resolver = "idle-naqel.testplugin",
            Settings = new Dictionary<string, IReadOnlyDictionary<string, string>> { ["idle-naqel.testplugin"] = new Dictionary<string, string> { ["speed"] = "1" } }
        }, Token)));
        Assert.Equal(2, (await naqel.Transfers.ListAsync(Token)).Count);
    }

    [Fact]
    public async Task A_link_is_looked_at_by_the_engine_that_would_run_it_before_a_transfer_is_added()
    {
        InstallTestPlugin();
        var naqel = await StartAsync();
        const string idle = "idle-naqel.testplugin";

        var found = await naqel.Transfers.InspectAsync(new InspectLinkRequest(new Uri("idle:clip")), Token);
        Assert.Equal((idle, "clip", "image/png"), (found.Resolver, found.View!.Title, found.View.ImageType));
        Assert.Equal([1, 2, 3], found.View.Image.ToArray());
        Assert.Equal(Fact.NumberOf("length", "Length", FactKind.Duration, 90), Assert.Single(found.View.Facts));
        // Its blocks, each of its own kind
        Assert.Equal(3, found.View.Blocks.Count);
        var pace = Assert.Single(Assert.IsType<FieldsBlock>(found.View.Blocks[0]).Fields);
        Assert.Equal(["slow", "fast"], pace.Choices);
        Assert.Equal(Fact.NumberOf("size", "Size", FactKind.Bytes, 5), Assert.Single(pace.ChoiceFacts["slow"]));
        var notice = Assert.IsType<NoticeBlock>(found.View.Blocks[1]);
        Assert.Equal((NoticeTone.Warning, "Idle", "It takes no transfers", "idle"), (notice.Tone, notice.Title, notice.Text, notice.Key));
        var parts = Assert.IsType<ItemsBlock>(found.View.Blocks[2]);
        Assert.Equal(("parts", "Parts"), (parts.Key, parts.Title));
        Assert.Equal(Fact.NumberOf("size", "Size", FactKind.Bytes, 3), Assert.Single(parts.Items[0].Facts));
        var second = Assert.Single(parts.Items[1].Children);
        Assert.Equal(("second", false, true), (second.Id, second.Chosen, parts.Items[0].Chosen));
        // For a transfer for each: their links, where they belong, and what's about them all
        Assert.Equal([(new Uri("idle:first"), "clip"), (new Uri("idle:second"), "clip/rest")], new[] { parts.Items[0], second }.Select(item => (item.Link!, item.Folder)));
        Assert.Equal((true, "pace"), (parts.HasMore, Assert.Single(parts.ListSettings)));
        Assert.Equal(["pace"], found.View.RefreshOn);

        // Again, with what's chosen so far, by the engine chosen for a link that isn't its own
        var again = await naqel.Transfers.InspectAsync(new InspectLinkRequest(new Uri("https://example.test/page")) { Resolver = idle, Settings = new Dictionary<string, string> { ["pace"] = "slow" } }, Token);
        Assert.Equal((idle, "/page"), (again.Resolver, again.View!.Title));
        Assert.Equal(["slow"], Assert.Single(Assert.IsType<FieldsBlock>(again.View.Blocks[0]).Fields).Choices);

        // Naqel's own has nothing to say of a location's file, which the UIs list themselves
        Assert.Equal(new InspectedLink("naqel", null), await naqel.Transfers.InspectAsync(new InspectLinkRequest(new Uri("location://downloads/file.iso")), Token));

        // What can't be looked at says why, as adding it does
        var gone = await Assert.ThrowsAsync<NaqelException>(() => naqel.Transfers.InspectAsync(new InspectLinkRequest(new Uri("idle:gone")), Token));
        Assert.Equal((NaqelErrorCode.NotFound, "It's gone"), (gone.Code, gone.Message));
        var unhandled = await Assert.ThrowsAsync<NaqelException>(() => naqel.Transfers.InspectAsync(new InspectLinkRequest(new Uri("nothing:x")), Token));
        Assert.Equal(NaqelErrorCode.UnsupportedLink, unhandled.Code);
        Assert.Equal("transfers.noSuchResolver", await KeyOfAsync(() => naqel.Transfers.InspectAsync(new InspectLinkRequest(new Uri("idle:x")) { Resolver = "nothing" }, Token)));
        Assert.Equal("settings.unknown", await KeyOfAsync(() => naqel.Transfers.InspectAsync(new InspectLinkRequest(new Uri("idle:x")) { Settings = new Dictionary<string, string> { ["speed"] = "1" } }, Token)));
        Assert.Empty(await naqel.Transfers.ListAsync(Token));
    }

    [Fact]
    public async Task A_sites_link_shows_its_files_and_its_transfer_moves_only_those_chosen()
    {
        InstallTestPlugin();
        var naqel = await StartAsync();
        await FolderAsync(naqel, "downloads", Downloads);

        // One file: what it's called and how big it is, with nothing to choose
        var one = (await naqel.Transfers.InspectAsync(new InspectLinkRequest(new Uri("greeting:world")), Token)).View!;
        Assert.Equal(("world.txt", 0), (one.Title, one.Blocks.Count));
        Assert.Equal(Fact.NumberOf("size", "Size", FactKind.Bytes, 5), Assert.Single(one.Facts));

        // A folder: its files as a tree, each chosen as something without a comma, whatever its name has
        var everyone = new Uri("greeting:everyone");
        var found = await naqel.Transfers.InspectAsync(new InspectLinkRequest(everyone), Token);
        Assert.Equal(("naqel", "everyone"), (found.Resolver, found.View!.Title));
        Assert.Equal([Fact.NumberOf("size", "Size", FactKind.Bytes, 12), Fact.NumberOf("files", "Files", FactKind.Count, 2)], found.View.Facts);
        var files = Assert.IsType<ItemsBlock>(Assert.Single(found.View.Blocks));
        Assert.Equal("files", files.Key);
        var folder = Assert.Single(files.Items);
        Assert.Equal(["good, bye.txt", "hello.txt"], folder.Children.Select(file => file.Title));
        Assert.All(folder.Children, file => Assert.DoesNotContain(',', file.Id));
        Assert.Contains(Assert.Single(await naqel.Resolvers.ListAsync(Token), resolver => resolver.Name == "naqel").TransferSettings, setting => setting is { Key: "files", Multiple: true });

        AddTransferRequest Choosing(string chosen) => new(everyone) { Destination = ToDownloads, Settings = new Dictionary<string, IReadOnlyDictionary<string, string>> { ["naqel"] = new Dictionary<string, string> { ["files"] = chosen } } };
        var chosen = await naqel.Transfers.AddAsync(Choosing(folder.Children[0].Id), Token);
        await CompletedAsync(naqel, chosen.Id);
        Assert.Equal("everyone/good, bye.txt", Assert.Single((await naqel.Transfers.GetAsync(chosen.Id, Token)).Progress.Files).Path);
        Assert.Equal(["good, bye.txt"], Directory.GetFiles(Path.Combine(Downloads, "everyone")).Select(Path.GetFileName));

        // One whose files are all gone fails, saying so, rather than completing with nothing
        var gone = await naqel.Transfers.AddAsync(Choosing("0123456789ab"), Token);
        await Eventually.Async(() => naqel.Transfers.GetAsync(gone.Id, Token).Result.State == TransferStatus.Failed, "the transfer failed");
        Assert.Equal(TransferErrorKind.NotFound, (await naqel.Transfers.GetAsync(gone.Id, Token)).Error!.Kind);
    }

    [Fact]
    public async Task Each_of_what_a_link_holds_can_have_a_transfer_of_its_own_which_goes_where_one_for_all_puts_it()
    {
        InstallTestPlugin();
        var naqel = await StartAsync();
        await FolderAsync(naqel, "downloads", Downloads);
        var view = (await naqel.Transfers.InspectAsync(new InspectLinkRequest(new Uri("greeting:everyone")), Token)).View!;
        var files = Assert.Single(Assert.Single(view.Blocks.OfType<ItemsBlock>()).Items).Children;

        AddTransferRequest[] Each(Uri? destination) => [.. files.Select(file => new AddTransferRequest(file.Link!) { Destination = destination, Folder = file.Folder, Title = file.Title })];
        async Task<TransferInfo[]> DoneAsync(Uri? destination)
        {
            var added = await naqel.Transfers.AddManyAsync(Each(destination), Token);
            Assert.All(added, result => Assert.Null(result.Error));
            await Task.WhenAll(added.Select(result => CompletedAsync(naqel, result.Transfer!.Id)));
            return await Task.WhenAll(added.Select(result => naqel.Transfers.GetAsync(result.Transfer!.Id, Token)));
        }

        // Called what the list calls them until they say themselves
        var transfers = await DoneAsync(ToDownloads);
        Assert.Equal([("greeting:bye", "good, bye.txt"), ("greeting:hello", "hello.txt")], transfers.Select(transfer => (transfer.Reference.OriginalString, transfer.Title!)));
        Assert.All(transfers, transfer => Assert.Equal(new Uri("location://downloads/everyone/"), transfer.Destination));
        Assert.Equal(["everyone/bye.txt", "everyone/hello.txt"], Saved());

        // Also where the rules say, which are asked again once it's known what a transfer holds
        await RulesAsync(naqel, new DestinationRule(ToDownloads) { Types = [FileType.Document], Folder = "{type}" });
        transfers = await DoneAsync(destination: null);
        Assert.All(transfers, transfer => Assert.Equal(new Uri("location://downloads/Documents/everyone/"), transfer.Destination));
        Assert.Equal(["Documents/everyone/bye.txt", "Documents/everyone/hello.txt", "everyone/bye.txt", "everyone/hello.txt"], Saved());

        // The folder for them goes with the last one removed with its file, but not one the rules or the user chose
        await naqel.Transfers.RemoveAsync(transfers[0].Id, deleteData: true, Token);
        Assert.Equal(["Documents/everyone/hello.txt", "everyone/bye.txt", "everyone/hello.txt"], Saved());
        foreach (var transfer in (await naqel.Transfers.ListAsync(Token)).ToList())
        {
            await naqel.Transfers.RemoveAsync(transfer.Id, deleteData: true, Token);
        }
        Assert.Equal(["Documents"], Directory.GetFileSystemEntries(Downloads, "*", SearchOption.AllDirectories).Select(Path.GetFileName));

        // One without a title has none, and a folder can't lead out of the destination
        Assert.Null((await naqel.Transfers.AddAsync(new AddTransferRequest(new Uri("greeting:x")) { Destination = ToDownloads, Title = "  " }, Token)).Title);
        foreach (var folder in new[] { "../out", "/etc", "a\\b", "a//b" })
        {
            Assert.Equal("transfers.folder", await KeyOfAsync(() => naqel.Transfers.AddAsync(new AddTransferRequest(new Uri("greeting:x")) { Destination = ToDownloads, Folder = folder }, Token)));
        }
    }

    [Fact]
    public async Task A_destination_an_engine_cant_save_to_is_refused_for_its_transfers_and_a_rule_for_it_passed_over()
    {
        var uploads = new UploadResolver();
        var naqel = await StartAsync(builtIns: new BuiltInPlugin("test.pieces", registry =>
        {
            registry.AddEngine(new MembersEngine("pieces") { Needs = StorageNeeds.LocalFolder });
            registry.AddResolver(new TransferResolver { Targets = uploads, Role = ResolverRole.Protocol });
        }));
        await FolderAsync(naqel, "downloads", Downloads);
        Uri pieces = new("pieces:x"), link = new("upload://files.test/in/");
        await RulesAsync(naqel, new DestinationRule(link), new DestinationRule(ToDownloads) { Folder = "torrents" });
        var gone = await naqel.Transfers.AddAsync(new AddTransferRequest(new Uri(Path.Combine(_temp, "gone.txt"))) { Destination = link }, Token);
        await Eventually.Async(() => naqel.Transfers.GetAsync(gone.Id, Token).Result.State == TransferStatus.Failed, "there's no such file");
        // Any engine's files are uploaded there
        Assert.Equal(link, (await naqel.Transfers.AddAsync(new AddTransferRequest(pieces), Token)).Destination);

        // As once the plugin that does is removed
        uploads.IsGone = true;
        Assert.Equal("transfers.nothingUploads", await KeyOfAsync(() => naqel.Transfers.AddAsync(new AddTransferRequest(pieces) { Destination = link }, Token)));
        Assert.Equal("transfers.cannotSaveThere", await KeyOfAsync(() => naqel.Transfers.SetResolverAsync(gone.Id, "pieces", Token)));
        Assert.Equal(new Uri(ToDownloads, "torrents/"), (await naqel.Transfers.AddAsync(new AddTransferRequest(pieces), Token)).Destination);
    }

    [Fact]
    public async Task A_transfer_of_a_magnet_link_is_called_what_the_link_says_unless_its_given_a_title()
    {
        var naqel = await StartAsync(builtIns: new BuiltInPlugin("test.magnets", registry => registry.AddEngine(new MembersEngine("magnet"))));
        await FolderAsync(naqel, "downloads", Downloads);
        async Task<string?> TitleOfAsync(string link, string? title = null) =>
            (await naqel.Transfers.AddAsync(new AddTransferRequest(new Uri(link)) { Destination = ToDownloads, Title = title }, Token)).Title;

        Assert.Equal("An album: live", await TitleOfAsync("magnet:?xt=urn:btih:abc&dn=An+album%3A+live&tr=udp%3A%2F%2Ftracker.test"));
        Assert.Equal("Mine", await TitleOfAsync("magnet:?xt=urn:btih:abd&dn=An+album", "Mine"));
        Assert.Null(await TitleOfAsync("magnet:?xt=urn:btih:abe"));
    }

    // Takes the links of its scheme, and any it's chosen for, and says each is for members
    private sealed class MembersEngine(string scheme) : ITransferEngine
    {
        public string Name => scheme;

        public EngineCapabilities Capabilities { get; } = new() { AcceptsAnyLink = true };

        public StorageNeeds Needs { get; init; }

        public bool CanHandle(Uri reference) => reference.Scheme == scheme;

        public Task<PluginView?> InspectAsync(Uri reference, IReadOnlyDictionary<string, string> settings, CancellationToken cancellationToken) =>
            throw new TransferException("For members only", TransferErrorKind.Unauthorized, side: TransferSide.Source);

        public Task StartAsync(IEngineHost host, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task<IEngineTransfer> AddAsync(TransferRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IEngineTransfer?> AttachAsync(TransferRequest request, string engineTransferId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task SetLimitsAsync(EngineLimits limits, CancellationToken cancellationToken) => Task.CompletedTask;

        public ValueTask DisposeAsync() => default;
    }

    [Fact]
    public async Task A_link_goes_to_the_resolver_chosen_for_it_or_the_first_that_takes_it_in_the_users_order()
    {
        InstallTestPlugin();
        var naqel = await StartAsync();
        await FolderAsync(naqel, "downloads", Downloads);
        await using var events = new EventRecorder(naqel);

        Assert.Equal([("idle-naqel.testplugin", "idle-naqel.testplugin", "Naqel.TestPlugin"), ("courier", "naqel", "Naqel.TestPlugin"), ("naqel", "naqel", null)],
            (await naqel.Resolvers.ListAsync(Token)).Select(resolver => (resolver.Name, resolver.Engine, resolver.PluginId)));
        Uri[] links = [new("greeting:world"), new("greeting:express"), new("nothing:x"), new("relative", UriKind.Relative)];
        var found = await naqel.Resolvers.FindAsync(new FindResolversRequest(links), Token);
        Assert.Equal(["courier,naqel", "courier,naqel", "", ""], found.Select(link => string.Join(',', link.Names)));
        Assert.Equal(["naqel", "courier", null, null], found.Select(link => link.Automatic));

        var chosen = await naqel.Transfers.AddAsync(new AddTransferRequest(links[0]) { Destination = ToDownloads, Resolver = "courier" }, Token);
        Assert.Equal(("naqel", "courier"), (chosen.Engine, chosen.Resolver));
        await CompletedAsync(naqel, chosen.Id);
        Assert.Equal("Brought world", await File.ReadAllTextAsync(Path.Combine(Downloads, "brought.txt"), Token));
        Assert.Equal("naqel", (await naqel.Transfers.AddAsync(new AddTransferRequest(links[0]) { Destination = ToDownloads }, Token)).Resolver);

        // Put last, it takes nothing by itself that Naqel's own takes; the order is kept, also a name nothing has now
        await naqel.Settings.SetAsync((await naqel.Settings.GetAsync(Token)) with { ResolverOrder = ["naqel", "gone", "courier"] }, Token);
        await events.WaitForAsync<EnginesChanged>(_ => true, "the resolvers' new order was told");
        Assert.Equal("naqel", (await naqel.Resolvers.FindAsync(new FindResolversRequest(links), Token))[1].Automatic);
        await StopAsync(naqel);
        naqel = await StartAsync();
        Assert.Equal(["naqel", "gone", "courier"], (await naqel.Settings.GetAsync(Token)).ResolverOrder);
        Assert.Equal(["idle-naqel.testplugin", "naqel", "courier"], (await naqel.Resolvers.ListAsync(Token)).Select(resolver => resolver.Name));
        Assert.Equal("courier", (await naqel.Transfers.GetAsync(chosen.Id, Token)).Resolver);
        Assert.Equal("settings.resolverOrder", await KeyOfAsync(async () => await naqel.Settings.SetAsync((await naqel.Settings.GetAsync(Token)) with { ResolverOrder = ["naqel", "naqel"] }, Token)));

        // Chosen, it says what it needs
        var signedOut = await Assert.ThrowsAsync<NaqelException>(() => naqel.Transfers.InspectAsync(new InspectLinkRequest(new Uri("greeting:signed")) { Resolver = "courier" }, Token));
        Assert.Contains("Sign in first", signedOut.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_transfer_that_failed_with_one_resolver_starts_over_with_another()
    {
        InstallTestPlugin();
        var naqel = await StartAsync();
        await FolderAsync(naqel, "downloads", Downloads);
        var transfer = await naqel.Transfers.AddAsync(new AddTransferRequest(new Uri("greeting:refused")) { Destination = ToDownloads, Resolver = "courier" }, Token);
        await Eventually.Async(() => naqel.Transfers.GetAsync(transfer.Id, Token).Result.State == TransferStatus.Failed, "the courier refused it");

        await naqel.Transfers.SetResolverAsync(transfer.Id, "naqel", Token);

        await CompletedAsync(naqel, transfer.Id);
        Assert.Equal("naqel", (await naqel.Transfers.GetAsync(transfer.Id, Token)).Resolver);
        Assert.True(File.Exists(Path.Combine(Downloads, "refused.txt")));
        Assert.Equal(NaqelErrorCode.InvalidState, await CodeOfAsync(() => naqel.Transfers.SetResolverAsync(transfer.Id, "courier", Token)));
        Assert.Equal("transfers.noSuchResolver", await KeyOfAsync(() => naqel.Transfers.SetResolverAsync(transfer.Id, "nobody", Token)));
        Assert.Equal("transfers.notFound", await KeyOfAsync(() => naqel.Transfers.SetResolverAsync("nothing", "naqel", Token)));
    }
}
