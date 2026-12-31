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

// The contracts: adding, changing and trying locations
public sealed partial class NaqelContractTests
{
    [Fact]
    public async Task Without_local_files_transfers_reach_files_only_through_storage_locations()
    {
        var naqel = await StartAsync(localFiles: false);
        await FolderAsync(naqel, "downloads", Downloads);
        await FolderAsync(naqel, "inbox", Path.Combine(_temp, "in"));
        var file = WriteFile("in/a.txt", "hello");

        Assert.False((await naqel.GetInfoAsync(Token)).LocalFiles);
        Assert.Equal(NaqelErrorCode.UnsupportedLink, await CodeOfAsync(() => naqel.Transfers.AddAsync(new AddTransferRequest(new Uri(file)) { Destination = ToDownloads }, Token)));
        Assert.Equal(NaqelErrorCode.InvalidArgument, await CodeOfAsync(() => naqel.Transfers.AddAsync(new AddTransferRequest(new Uri("location://inbox/a.txt")) { Destination = new Uri(Downloads + Path.DirectorySeparatorChar) }, Token)));
        Assert.Equal(NaqelErrorCode.InvalidArgument, await CodeOfAsync(() => naqel.Settings.SetAsync(new NaqelSettings { DefaultDestination = new Uri(Downloads) }, Token)));

        var transfer = await naqel.Transfers.AddAsync(new AddTransferRequest(new Uri("location://inbox/a.txt")) { Destination = ToDownloads }, Token);
        await CompletedAsync(naqel, transfer.Id);
        Assert.Equal("hello", File.ReadAllText(Path.Combine(Downloads, "a.txt")));
    }

    [Fact]
    public async Task Without_local_files_transfers_still_upload_to_links_something_saves_to()
    {
        var uploads = new UploadResolver();
        var naqel = await StartAsync(localFiles: false, builtIns: new BuiltInPlugin("test.upload", registry => registry.AddResolver(new TransferResolver { Targets = uploads, Role = ResolverRole.Protocol })));
        await FolderAsync(naqel, "inbox", Path.Combine(_temp, "in"));
        WriteFile("in/a.txt", "hello");
        var file = new Uri("location://inbox/a.txt");

        var transfer = await naqel.Transfers.AddAsync(new AddTransferRequest(file) { Destination = new Uri("upload://example.test/folder/") }, Token);
        var nothing = await CodeOfAsync(() => naqel.Transfers.AddAsync(new AddTransferRequest(file) { Destination = new Uri("nothing://example.test/") }, Token));

        Assert.Equal(new Uri("upload://example.test/folder/"), transfer.Destination);
        Assert.Equal(NaqelErrorCode.UnsupportedLink, nothing);
    }

    // Takes upload: links, which is all the check before a transfer starts looks at
    private sealed class UploadResolver : ITargetResolver
    {
        public bool IsGone { get; set; }

        public bool CanResolve(Uri destination) => destination.Scheme == "upload" && !IsGone;

        public ValueTask<ITransferTarget> ResolveAsync(Uri destination, string relativePath, SourceInfo? info, ResolveContext context, CancellationToken cancellationToken) =>
            throw new TransferException("Uploads aren't real here", TransferErrorKind.Unsupported);
    }

    [Fact]
    public async Task A_location_is_checked_before_its_added()
    {
        var naqel = await StartAsync();
        await FolderAsync(naqel, "downloads", Downloads);

        Assert.Equal(NaqelErrorCode.AlreadyExists, await CodeOfAsync(() => FolderAsync(naqel, "downloads", _temp)));
        Assert.Equal(NaqelErrorCode.InvalidArgument, await CodeOfAsync(() => FolderAsync(naqel, "Not A Name", _temp)));
        Assert.Equal(NaqelErrorCode.InvalidArgument, await CodeOfAsync(() => FolderAsync(naqel, "relative", "some/folder")));
        Assert.Equal(NaqelErrorCode.InvalidArgument, await CodeOfAsync(() => naqel.Locations.AddAsync(new AddLocationRequest("nopath", NaqelApp.FolderKind), Token)));
        Assert.Equal(NaqelErrorCode.InvalidArgument, await CodeOfAsync(() => naqel.Locations.AddAsync(new AddLocationRequest("cloud", "no-such-kind"), Token)));
        Assert.Equal(NaqelErrorCode.InvalidArgument, await CodeOfAsync(() => naqel.Locations.AddAsync(new AddLocationRequest("extra", NaqelApp.FolderKind)
        {
            Settings = new Dictionary<string, string> { ["path"] = _temp, ["colour"] = "blue" }
        }, Token)));
        Assert.Equal(NaqelErrorCode.NotFound, await CodeOfAsync(() => naqel.Locations.RemoveAsync("missing", Token)));

        Assert.Equal(["downloads"], (await naqel.Locations.ListAsync(Token)).Select(location => location.Name));
        Assert.Equal([NaqelApp.FolderKind], (await naqel.Locations.ListKindsAsync(Token)).Select(kind => kind.Kind));
        await naqel.Locations.RemoveAsync("downloads", Token);
        Assert.Empty(await naqel.Locations.ListAsync(Token));
    }

    [Theory]
    [InlineData("Films on the NAS", "films-on-the-nas")]
    [InlineData("  Büro & Entwürfe!  ", "buro-entwurfe")]
    [InlineData("أفلام", "location")]
    [InlineData("0123456789012345678901234567890123456789012345678901234567 more", "0123456789012345678901234567890123456789012345678901234567")]
    public async Task A_location_is_called_anything_and_its_name_in_links_is_made_from_that(string title, string name)
    {
        var naqel = await StartAsync();

        var added = await TitledAsync(naqel, title);

        Assert.Equal((title.Trim(), name, $"location://{name}/"), (added.Title, added.Name, added.Uri.ToString()));
        // Another whose name would be the same gets a number, and one called the same is refused
        Assert.Equal($"{name}-2", (await TitledAsync(naqel, name + "?")).Name);
        Assert.Equal("locations.exists", await KeyOfAsync(() => TitledAsync(naqel, title.ToUpperInvariant())));
        Assert.Equal("locations.noTitle", await KeyOfAsync(() => TitledAsync(naqel, "  ")));
        Assert.Equal("locations.noTitle", await KeyOfAsync(() => TitledAsync(naqel, null)));
    }

    private Task<LocationInfo> TitledAsync(INaqel naqel, string? title) =>
        naqel.Locations.AddAsync(new AddLocationRequest(null, NaqelApp.FolderKind) { Title = title, Settings = new Dictionary<string, string> { ["path"] = _temp } }, Token);

    [Fact]
    public async Task A_location_is_changed_in_place_its_secrets_kept_unless_given_and_its_transfers_save_where_it_now_says()
    {
        var passwords = new List<string>();
        var vault = new BuiltInPlugin("test.vault", registry => registry.AddStorageKind(new StorageKind("vault", "Vault",
            [new SettingDefinition("root", "Root", SettingKind.Text) { Required = true }, new SettingDefinition("password", "Password", SettingKind.Secret) { Required = true }],
            settings =>
            {
                passwords.Add(settings["password"]);
                return new FileStorage(settings["root"]);
            })));
        var naqel = await StartAsync(builtIns: vault);
        await naqel.Locations.AddAsync(new AddLocationRequest("vault", "vault")
        {
            Settings = new Dictionary<string, string> { ["root"] = Downloads, ["password"] = "first" }
        }, Token);
        await FolderAsync(naqel, "after", _temp);
        await using var events = new EventRecorder(naqel);
        var elsewhere = Path.Combine(_temp, "elsewhere");

        // The password isn't given, so it's kept; the root changes
        var changed = await naqel.Locations.UpdateAsync("vault", new UpdateLocationRequest
        {
            Settings = new Dictionary<string, string> { ["root"] = elsewhere }
        }, Token);

        Assert.Equal(elsewhere, changed.Settings["root"]);
        Assert.Equal(["password"], changed.Secrets);
        Assert.Equal(["first", "first"], passwords);
        await events.WaitForAsync<LocationsChanged>(_ => true, "the locations changed");
        // It keeps its place in the list
        Assert.Equal(["vault", "after"], (await naqel.Locations.ListAsync(Token)).Select(location => location.Name));
        var transfer = await naqel.Transfers.AddAsync(new AddTransferRequest(new Uri(WriteFile("in/a.txt", "a"))) { Destination = new Uri("location://vault/") }, Token);
        await CompletedAsync(naqel, transfer.Id);
        Assert.True(File.Exists(Path.Combine(elsewhere, "a.txt")));
        Assert.False(File.Exists(Path.Combine(Downloads, "a.txt")));

        await naqel.Locations.UpdateAsync("vault", new UpdateLocationRequest
        {
            Settings = new Dictionary<string, string> { ["root"] = elsewhere, ["password"] = "second" }
        }, Token);
        Assert.Equal("second", passwords[^1]);

        // As many transfers as it's given, for as long as it is
        Task<LocationInfo> LimitAsync(int? most) => naqel.Locations.UpdateAsync("vault", new UpdateLocationRequest { Settings = new Dictionary<string, string> { ["root"] = elsewhere }, MaxActiveTransfers = most }, Token);
        Assert.Equal(2, (await LimitAsync(2)).MaxActiveTransfers);
        Assert.Equal(2, (await naqel.Locations.ListAsync(Token))[0].MaxActiveTransfers);
        Assert.Null((await LimitAsync(null)).MaxActiveTransfers);
        Assert.Equal(NaqelErrorCode.InvalidArgument, await CodeOfAsync(() => LimitAsync(-1)));
        Assert.DoesNotContain(await DatabaseColumnAsync("SELECT coalesce(Secrets, '') || Settings FROM Locations"), value => value.Contains("second", StringComparison.Ordinal));
        await StopAsync(naqel);

        passwords.Clear();
        var again = await StartAsync(builtIns: vault);
        var kept = (await again.Locations.ListAsync(Token))[0];
        Assert.Equal(elsewhere, kept.Settings["root"]);
        Assert.Equal(["second"], passwords);
    }

    [Fact]
    public async Task A_change_to_a_location_is_checked_and_one_refused_leaves_it_as_it_was()
    {
        var naqel = await StartAsync();
        var inbox = await FolderAsync(naqel, "inbox", Downloads);

        Assert.Equal(NaqelErrorCode.NotFound, await CodeOfAsync(() => naqel.Locations.UpdateAsync("nowhere", new UpdateLocationRequest
        {
            Settings = new Dictionary<string, string> { ["path"] = _temp }
        }, Token)));
        Assert.Equal(NaqelErrorCode.InvalidArgument, await CodeOfAsync(() => naqel.Locations.UpdateAsync("inbox", new UpdateLocationRequest(), Token)));
        Assert.Equal(NaqelErrorCode.InvalidArgument, await CodeOfAsync(() => naqel.Locations.UpdateAsync("inbox", new UpdateLocationRequest
        {
            Settings = new Dictionary<string, string> { ["path"] = "some/folder" }
        }, Token)));
        Assert.Equal(NaqelErrorCode.InvalidArgument, await CodeOfAsync(() => naqel.Locations.UpdateAsync("inbox", new UpdateLocationRequest
        {
            Settings = new Dictionary<string, string> { ["path"] = _temp, ["colour"] = "blue" }
        }, Token)));

        var still = Assert.Single(await naqel.Locations.ListAsync(Token));
        Assert.Equal(inbox.Settings, still.Settings);
        var transfer = await naqel.Transfers.AddAsync(new AddTransferRequest(new Uri(WriteFile("in/a.txt", "a"))) { Destination = new Uri("location://inbox/") }, Token);
        await CompletedAsync(naqel, transfer.Id);
        Assert.True(File.Exists(Path.Combine(Downloads, "a.txt")));
    }

    [Fact]
    public async Task A_kind_makes_a_locations_settings_ready_before_its_added_changed_or_tried()
    {
        var prepared = 0;
        var keyed = new BuiltInPlugin("test.keyed", registry => registry.AddStorageKind(new StorageKind("keyed", "Keyed",
            [new SettingDefinition("root", "Root", SettingKind.Text) { Required = true }, new SettingDefinition("key", "Key", SettingKind.Text)],
            settings => new FileStorage(settings["root"]))
        {
            Prepare = (settings, _) =>
            {
                prepared++;
                // A key learned where none is given, as an SFTP server's; what isn't a setting isn't kept
                return settings["root"] == "/nowhere"
                    ? throw new ArgumentException("Nothing answers at /nowhere")
                    : Task.FromResult<IReadOnlyDictionary<string, string>>(new Dictionary<string, string>(settings) { ["key"] = settings.GetValueOrDefault("key") is { Length: > 0 } key ? key : "learned", ["extra"] = "x" });
            }
        }));
        var naqel = await StartAsync(builtIns: keyed);

        var added = await naqel.Locations.AddAsync(new AddLocationRequest("keyed", "keyed") { Settings = new Dictionary<string, string> { ["root"] = Downloads } }, Token);
        Assert.Equal(new Dictionary<string, string> { ["root"] = Downloads, ["key"] = "learned" }, added.Settings);
        var changed = await naqel.Locations.UpdateAsync("keyed", new UpdateLocationRequest { Settings = new Dictionary<string, string> { ["root"] = _temp, ["key"] = "given" } }, Token);
        Assert.Equal(new Dictionary<string, string> { ["root"] = _temp, ["key"] = "given" }, changed.Settings);
        var refused = await Assert.ThrowsAsync<NaqelException>(() => naqel.Locations.AddAsync(new AddLocationRequest("other", "keyed") { Settings = new Dictionary<string, string> { ["root"] = "/nowhere" } }, Token));
        Assert.Equal((NaqelErrorCode.InvalidArgument, "locations.storageFailed"), (refused.Code, refused.Key));
        Assert.Contains("Nothing answers at /nowhere", refused.Message, StringComparison.Ordinal);
        Assert.Equal(3, prepared);

        await naqel.Locations.TestSettingsAsync(new TestLocationRequest("keyed") { Settings = new Dictionary<string, string> { ["root"] = Downloads } }, Token);
        Assert.Equal(4, prepared);
        Assert.Equal(["keyed"], (await naqel.Locations.ListAsync(Token)).Select(location => location.Name));
    }

    [Fact]
    public async Task A_value_the_user_has_to_confirm_is_said_before_a_location_is_added_or_tried()
    {
        var opened = 0;
        var guarded = new BuiltInPlugin("test.guarded", registry => registry.AddStorageKind(new StorageKind("guarded", "Guarded",
            [new SettingDefinition("root", "Root", SettingKind.Text) { Required = true }, new SettingDefinition("key", "Server key", SettingKind.Text)],
            settings =>
            {
                opened++;
                return new FileStorage(settings["root"]);
            })
        {
            Prepare = (settings, _) => settings.GetValueOrDefault("key") is { Length: > 0 }
                ? Task.FromResult(settings)
                : throw new SettingConfirmationException("key", "SHA256:abc", "Confirm it")
        }));
        var naqel = await StartAsync(builtIns: guarded);
        var given = new Dictionary<string, string> { ["root"] = Downloads };

        foreach (var ask in new Func<Task>[]
        {
            () => naqel.Locations.AddAsync(new AddLocationRequest("nas", "guarded") { Settings = given }, Token),
            () => naqel.Locations.TestSettingsAsync(new TestLocationRequest("guarded") { Settings = given }, Token)
        })
        {
            var asked = await Assert.ThrowsAsync<NaqelException>(ask);
            Assert.Equal((NaqelErrorCode.InvalidArgument, "locations.confirmSetting"), (asked.Code, asked.Key));
            Assert.Equal(("key", "SHA256:abc"), (asked.Arguments["setting"], asked.Arguments["value"]));
        }
        Assert.Equal(0, opened);
        Assert.Empty(await naqel.Locations.ListAsync(Token));

        given["key"] = "SHA256:abc";
        Assert.Equal("SHA256:abc", (await naqel.Locations.AddAsync(new AddLocationRequest("nas", "guarded") { Settings = given }, Token)).Settings["key"]);
    }

    [Fact]
    public async Task A_location_whose_kind_is_gone_cant_be_changed()
    {
        var vault = new BuiltInPlugin("test.vault", registry => registry.AddStorageKind(new StorageKind("vault", "Vault",
            [new SettingDefinition("root", "Root", SettingKind.Text) { Required = true }], settings => new FileStorage(settings["root"]))));
        var naqel = await StartAsync(builtIns: vault);
        await naqel.Locations.AddAsync(new AddLocationRequest("vault", "vault") { Settings = new Dictionary<string, string> { ["root"] = Downloads } }, Token);
        await StopAsync(naqel);

        var without = await StartAsync();

        Assert.Equal(NaqelErrorCode.InvalidState, await CodeOfAsync(() => without.Locations.UpdateAsync("vault", new UpdateLocationRequest
        {
            Settings = new Dictionary<string, string> { ["root"] = _temp }
        }, Token)));
        Assert.Equal(Downloads, Assert.Single(await without.Locations.ListAsync(Token)).Settings["root"]);
    }

    [Fact]
    public async Task A_kept_location_is_tried_by_listing_it_and_writing_a_file_it_deletes_again()
    {
        var naqel = await StartAsync();
        await FolderAsync(naqel, "inbox", Downloads);
        WriteFile("downloads/a.txt", "a");
        // A folder that isn't there yet is made by the first file saved, as by the test's
        await FolderAsync(naqel, "later", Path.Combine(_temp, "later"));
        await FolderAsync(naqel, "file", WriteFile("not-a-folder", "x"));

        Assert.True((await naqel.Locations.TestAsync("inbox", Token)).Written);
        Assert.True((await naqel.Locations.TestAsync("later", Token)).Written);
        var failed = await Assert.ThrowsAsync<NaqelException>(() => naqel.Locations.TestAsync("file", Token));

        Assert.Equal((NaqelErrorCode.Failed, "locations.writeFailed"), (failed.Code, failed.Key));
        Assert.Equal(["a.txt"], Directory.GetFileSystemEntries(Downloads).Select(Path.GetFileName));
        Assert.Empty(Directory.GetFileSystemEntries(Path.Combine(_temp, "later")));
        Assert.Equal(NaqelErrorCode.NotFound, await CodeOfAsync(() => naqel.Locations.TestAsync("nowhere", Token)));
    }

    [Fact]
    public async Task Settings_are_tried_before_theyre_kept_with_a_changed_locations_secrets_where_none_are_given()
    {
        var vault = new BuiltInPlugin("test.vault", registry =>
        {
            registry.AddStorageKind(new StorageKind("vault", "Vault",
                [new SettingDefinition("root", "Root", SettingKind.Text) { Required = true }, new SettingDefinition("password", "Password", SettingKind.Secret) { Required = true }],
                settings => settings["password"] == "right" ? new FileStorage(settings["root"]) : throw new ArgumentException("The vault refused the password")));
            registry.AddStorageKind(new StorageKind("shelf", "Shelf", [new SettingDefinition("root", "Root", SettingKind.Text) { Required = true }],
                settings => new ReadOnlyStorage(new FileStorage(settings["root"]))));
            registry.AddStorageKind(new StorageKind("broken", "Broken", [], _ => new ReadOnlyStorage(new FileStorage(Path.GetTempPath()), broken: true)));
        });
        var naqel = await StartAsync(builtIns: vault);
        var vaultSettings = new Dictionary<string, string> { ["root"] = Downloads, ["password"] = "right" };
        await naqel.Locations.AddAsync(new AddLocationRequest("vault", "vault") { Settings = vaultSettings }, Token);

        Assert.True((await naqel.Locations.TestSettingsAsync(new TestLocationRequest("vault") { Settings = vaultSettings }, Token)).Written);
        // The password is the location's, as none is given
        Assert.True((await naqel.Locations.TestSettingsAsync(new TestLocationRequest("vault") { Name = "vault", Settings = new Dictionary<string, string> { ["root"] = _temp } }, Token)).Written);
        Assert.Equal(NaqelErrorCode.InvalidArgument, await CodeOfAsync(() => naqel.Locations.TestSettingsAsync(new TestLocationRequest("vault")
        {
            Settings = new Dictionary<string, string> { ["root"] = Downloads, ["password"] = "wrong" }
        }, Token)));
        Assert.Equal(NaqelErrorCode.InvalidArgument, await CodeOfAsync(() => naqel.Locations.TestSettingsAsync(new TestLocationRequest("vault") { Settings = new Dictionary<string, string> { ["root"] = Downloads } }, Token)));
        // A storage that can't delete isn't written to
        Assert.False((await naqel.Locations.TestSettingsAsync(new TestLocationRequest("shelf") { Settings = new Dictionary<string, string> { ["root"] = Downloads } }, Token)).Written);
        var broken = await Assert.ThrowsAsync<NaqelException>(() => naqel.Locations.TestSettingsAsync(new TestLocationRequest("broken"), Token));
        Assert.Equal((NaqelErrorCode.Failed, "locations.readFailed"), (broken.Code, broken.Key));
        Assert.Contains("The shelf fell over", broken.Message, StringComparison.Ordinal);
        Assert.Equal(NaqelErrorCode.NotFound, await CodeOfAsync(() => naqel.Locations.TestSettingsAsync(new TestLocationRequest("vault") { Name = "nowhere" }, Token)));
        Assert.Empty(Directory.GetFileSystemEntries(Downloads));
        Assert.Empty(Directory.GetFiles(_temp));
    }

    [Fact]
    public async Task A_locations_room_is_what_its_storage_says_nothing_where_it_cant_and_why_where_asking_fails()
    {
        var scales = new BuiltInPlugin("test.scales", registry =>
        {
            registry.AddStorageKind(new StorageKind("quota", "Quota", [], _ => new MeasuredStorage(new StorageDetails { Path = "/films", Backend = "nas:/films", BackendType = "nfs4", Available = 5_000, Total = 8_000 })));
            registry.AddStorageKind(new StorageKind("unlimited", "Unlimited", [], _ => new MeasuredStorage(new StorageDetails())));
            registry.AddStorageKind(new StorageKind("tipped", "Tipped", [], _ => new MeasuredStorage(new StorageDetails(), broken: true)));
            registry.AddStorageKind(new StorageKind("shelf", "Shelf", [], _ => new ReadOnlyStorage(new FileStorage(Downloads))));
        });
        var naqel = await StartAsync(builtIns: scales);
        foreach (var kind in new[] { "quota", "unlimited", "tipped", "shelf" })
        {
            await naqel.Locations.AddAsync(new AddLocationRequest(kind, kind), Token);
        }
        await FolderAsync(naqel, "inbox", Downloads);

        Assert.Equal(new LocationDetails { Available = 5_000, Total = 8_000, Path = "/films", Backend = "nas:/films", BackendType = "nfs4" }, await naqel.Locations.GetDetailsAsync("quota", Token));
        Assert.Equal(new LocationDetails(), await naqel.Locations.GetDetailsAsync("unlimited", Token));
        Assert.Equal(new LocationDetails(), await naqel.Locations.GetDetailsAsync("shelf", Token));
        // A folder's is its disk's
        var downloads = await naqel.Locations.GetDetailsAsync("inbox", Token);
        Assert.Equal((await new FileStorage(Downloads).GetDetailsAsync(Token)).Total, downloads.Total);
        Assert.Equal(Path.GetFullPath(Downloads), downloads.Path);
        Assert.NotNull(downloads.BackendType);
        Assert.NotNull(downloads.Available);
        var tipped = await Assert.ThrowsAsync<NaqelException>(() => naqel.Locations.GetDetailsAsync("tipped", Token));
        Assert.Equal((NaqelErrorCode.Failed, "locations.detailsFailed"), (tipped.Code, tipped.Key));
        Assert.Contains("The scales tipped over", tipped.Message, StringComparison.Ordinal);
        Assert.Equal(NaqelErrorCode.NotFound, await CodeOfAsync(() => naqel.Locations.GetDetailsAsync("nowhere", Token)));
    }

    // A storage that says how much room it has, or fails to
    private sealed class MeasuredStorage(StorageDetails details, bool broken = false) : IStorage, IStorageDetails
    {
        private readonly FileStorage _inner = new(Path.GetTempPath());

        public StorageCapabilities Capabilities => _inner.Capabilities;

        public Task<StorageDetails> GetDetailsAsync(CancellationToken cancellationToken) =>
            broken ? throw new TransferException("The scales tipped over", TransferErrorKind.Network) : Task.FromResult(details);

        public Task<StorageItem?> GetAsync(string path, CancellationToken cancellationToken) => _inner.GetAsync(path, cancellationToken);

        public IAsyncEnumerable<StorageItem> ListAsync(string folder, bool recursive, CancellationToken cancellationToken) => _inner.ListAsync(folder, recursive, cancellationToken);

        public ITransferSource OpenRead(StorageItem file) => _inner.OpenRead(file);

        public ITransferTarget OpenWrite(string path, WriteMode mode, SourceInfo? info) => _inner.OpenWrite(path, mode, info);
    }

    // A storage that reads only, or can't even do that
    private sealed class ReadOnlyStorage(IStorage inner, bool broken = false) : IStorage
    {
        public StorageCapabilities Capabilities => inner.Capabilities;

        public Task<StorageItem?> GetAsync(string path, CancellationToken cancellationToken) =>
            broken ? throw new TransferException("The shelf fell over", TransferErrorKind.Network) : inner.GetAsync(path, cancellationToken);

        public IAsyncEnumerable<StorageItem> ListAsync(string folder, bool recursive, CancellationToken cancellationToken) => inner.ListAsync(folder, recursive, cancellationToken);

        public ITransferSource OpenRead(StorageItem file) => inner.OpenRead(file);

        public ITransferTarget OpenWrite(string path, WriteMode mode, SourceInfo? info) => inner.OpenWrite(path, mode, info);
    }

    [Fact]
    public async Task A_location_whose_kind_is_gone_stays_listed_as_unavailable_and_comes_back_with_its_plugin_and_secrets()
    {
        string? password = null;
        var vault = new BuiltInPlugin("test.vault", registry => registry.AddStorageKind(new StorageKind("vault", "Vault",
            [new SettingDefinition("root", "Root", SettingKind.Text) { Required = true }, new SettingDefinition("password", "Password", SettingKind.Secret) { Required = true }],
            settings =>
            {
                password = settings["password"];
                return new FileStorage(settings["root"]);
            })));
        var naqel = await StartAsync(builtIns: vault);
        // Each kind says whose catalogs word it: Naqel's own folder none
        Assert.Equal([(NaqelApp.FolderKind, null), ("vault", "test.vault")], (await naqel.Locations.ListKindsAsync(Token)).Select(kind => (kind.Kind, kind.PluginId)).Order());
        var added = await naqel.Locations.AddAsync(new AddLocationRequest("vault", "vault")
        {
            Settings = new Dictionary<string, string> { ["root"] = Downloads, ["password"] = "pa55word" }
        }, Token);
        Assert.Equal(["root"], added.Settings.Keys);
        Assert.DoesNotContain(await DatabaseColumnAsync("SELECT coalesce(Secrets, '') || Settings FROM Locations"), value => value.Contains("pa55word", StringComparison.Ordinal));
        await StopAsync(naqel);

        var without = await StartAsync();
        var gone = Assert.Single(await without.Locations.ListAsync(Token));
        Assert.False(gone.Available);
        Assert.Contains("vault", gone.Problem, StringComparison.Ordinal);
        Assert.Equal(NaqelErrorCode.InvalidArgument, await CodeOfAsync(() => without.Transfers.AddAsync(new AddTransferRequest(new Uri(WriteFile("in/a.txt", "a"))) { Destination = new Uri("location://vault/") }, Token)));
        await StopAsync(without);

        password = null;
        var back = await StartAsync(builtIns: vault);
        Assert.True(Assert.Single(await back.Locations.ListAsync(Token)).Available);
        Assert.Equal("pa55word", password);
        var transfer = await back.Transfers.AddAsync(new AddTransferRequest(new Uri(WriteFile("in/b.txt", "b"))) { Destination = new Uri("location://vault/") }, Token);
        await CompletedAsync(back, transfer.Id);
    }
}
