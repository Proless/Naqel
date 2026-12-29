using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using Naqel.Client;
using Naqel.Contracts;
using Naqel.Data;
using Naqel.Desktop.Connections;

namespace Naqel.Desktop.Tests;

/// <summary>
/// The servers the app connects to: kept in the data folder, their keys apart, added after checking they
/// answer as a Naqel Server it can manage, opened with a link the key gets, and forgotten here and there.
/// </summary>
public sealed class ConnectionTests : IAsyncLifetime
{
    private const string Password = "server password";

    private readonly TestServers _servers = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private string Data => _servers.Desktop;

    private string Temp => _servers.Temp;

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public ValueTask DisposeAsync() => _servers.DisposeAsync();

    private WebApplicationFactory<global::Program> Server(string? password) => _servers.Start(password);

    private ServerConnector Connector(WebApplicationFactory<global::Program> server, IKeyStore? keys = null) =>
        new(new ConnectionStore(Data), keys ?? new FileKeyStore(Data), server.Server.CreateHandler);

    [Fact]
    public void Servers_are_kept_in_the_data_folder_in_the_order_they_were_added()
    {
        var store = new ConnectionStore(Data);
        Assert.Empty(store.List());
        var nas = new ServerConnection("1", "NAS", new Uri("http://nas:8080/")) { KeyId = "k1" };
        store.Save(nas);
        store.Save(new ServerConnection("2", "Office", new Uri("https://office.example/naqel/")));
        store.Save(nas with { Name = "Home NAS" });

        var again = new ConnectionStore(Data).List();
        Assert.Equal(["Home NAS", "Office"], again.Select(each => each.Name));
        Assert.Equal("k1", again[0].KeyId);
        store.Remove("1");
        Assert.Equal(["Office"], new ConnectionStore(Data).List().Select(each => each.Name));

        // What can't be read is no servers, not a failed start
        File.WriteAllText(Path.Combine(Data, ConnectionStore.FileName), "{ not json");
        Assert.Empty(new ConnectionStore(Data).List());
    }

    [Fact]
    public async Task The_file_keeps_keys_encrypted_for_this_data_folder_only()
    {
        var keys = new FileKeyStore(Data);
        Assert.Null(await keys.GetAsync("1", Token));
        await keys.SetAsync("1", "Naqel: NAS", "naqel_secret-key", Token);
        await keys.SetAsync("2", "Naqel: Office", "naqel_other-key", Token);
        Assert.Equal("naqel_secret-key", await new FileKeyStore(Data).GetAsync("1", Token));
        Assert.DoesNotContain("naqel_secret-key", File.ReadAllText(Path.Combine(Data, FileKeyStore.FileName)), StringComparison.Ordinal);

        // Copied to a data folder with other keys, it reads as no key, so the server asks to sign in again
        var elsewhere = Directory.CreateDirectory(Path.Combine(Temp, "elsewhere")).FullName;
        File.Copy(Path.Combine(Data, FileKeyStore.FileName), Path.Combine(elsewhere, FileKeyStore.FileName));
        Assert.Null(await new FileKeyStore(elsewhere).GetAsync("1", Token));

        await keys.RemoveAsync("1", Token);
        Assert.Null(await keys.GetAsync("1", Token));
        Assert.Equal("naqel_other-key", await keys.GetAsync("2", Token));
    }

    [Theory]
    [InlineData("nas:8080", "http://nas:8080/")]
    [InlineData("  http://nas:8080  ", "http://nas:8080/")]
    [InlineData("https://office.example/naqel", "https://office.example/naqel/")]
    [InlineData("http://192.168.1.10/", "http://192.168.1.10/")]
    public void An_address_is_kept_absolute_and_ending_with_a_slash(string typed, string kept) =>
        Assert.Equal(kept, ServerConnector.AddressOf(typed).AbsoluteUri);

    [Theory]
    [InlineData("")]
    [InlineData("ftp://nas/")]
    [InlineData("http://")]
    public void What_isnt_a_servers_address_says_so(string typed) =>
        Assert.Equal(ConnectionProblem.Unreachable, Assert.Throws<ConnectionException>(() => ServerConnector.AddressOf(typed)).Problem);

    [Fact]
    public void A_server_too_old_or_too_new_is_said_to_be()
    {
        Assert.Null(ServerConnector.VersionProblem(new NaqelInfo("1.0.0")));
        Assert.Contains("too new", ServerConnector.VersionProblem(new NaqelInfo("9.0.0") { ContractVersions = [NaqelContract.Version + 1] }), StringComparison.Ordinal);
        Assert.Contains("too old", ServerConnector.VersionProblem(new NaqelInfo("0.0.1") { ContractVersions = [NaqelContract.Version - 1] }), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_server_without_a_password_is_added_without_a_key_and_opens_at_once()
    {
        var server = Server(password: null);
        var connector = Connector(server);
        var added = await connector.AddAsync("", server.Server.BaseAddress.AbsoluteUri, null, Token);
        Assert.Null(added.KeyId);
        Assert.Equal(server.Server.BaseAddress.Host, added.Name);
        Assert.Equal([added], connector.Connections);

        var link = await connector.OpenAsync(added, Token);
        Assert.Equal(server.Server.BaseAddress.Authority, link.Authority);
    }

    [Fact]
    public async Task A_server_with_a_password_gets_a_key_of_the_apps_and_is_opened_and_forgotten_with_it()
    {
        var server = Server(Password);
        var keys = new FileKeyStore(Data);
        var connector = Connector(server, keys);
        var address = server.Server.BaseAddress.AbsoluteUri;

        Assert.Equal(ConnectionProblem.NeedsPassword, (await Assert.ThrowsAsync<ConnectionException>(() => connector.AddAsync("NAS", address, null, Token))).Problem);
        Assert.Equal(ConnectionProblem.Unauthorized, (await Assert.ThrowsAsync<ConnectionException>(() => connector.AddAsync("NAS", address, "not it", Token))).Problem);
        Assert.Empty(connector.Connections);

        var added = await connector.AddAsync(" NAS ", address, Password, Token);
        Assert.Equal("NAS", added.Name);
        Assert.NotNull(added.KeyId);
        var key = await keys.GetAsync(added.Id, Token);
        Assert.StartsWith("naqel_", key, StringComparison.Ordinal);
        // The password isn't kept anywhere
        foreach (var file in Directory.GetFiles(Data))
        {
            Assert.DoesNotContain(Password, File.ReadAllText(file), StringComparison.Ordinal);
        }

        // Opening it, the window signs in with a link, once
        var link = await connector.OpenAsync(added, Token);
        using var window = server.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });
        using (var opened = await window.GetAsync(link, Token))
        {
            Assert.Equal(HttpStatusCode.Redirect, opened.StatusCode);
        }
        using (var jobs = await window.GetAsync(new Uri("api/v1/jobs", UriKind.Relative), Token))
        {
            Assert.Equal(HttpStatusCode.OK, jobs.StatusCode);
        }
        await using (var client = await connector.ClientAsync(added, Token))
        {
            Assert.Empty(await client.Jobs.ListAsync(Token));
        }

        // Forgotten, its key goes there and here
        await connector.RemoveAsync(added, Token);
        Assert.Empty(connector.Connections);
        Assert.Null(await keys.GetAsync(added.Id, Token));
        await using var withOldKey = new NaqelClient(server.Server.BaseAddress, new NaqelClientOptions { CreateHandler = server.Server.CreateHandler, ApiKey = key });
        Assert.Equal(NaqelErrorCode.Unauthorized, (await Assert.ThrowsAsync<NaqelException>(() => withOldKey.Jobs.ListAsync(Token))).Code);
    }

    // A keyring whose prompt the user dismisses while it's locked
    private sealed class LockedKeyring(IKeyStore inner) : IKeyStore
    {
        public bool Locked { get; set; }

        public string Where => inner.Where;

        public Task<string?> GetAsync(string connectionId, CancellationToken cancellationToken = default) => Unlocked().GetAsync(connectionId, cancellationToken);

        public Task SetAsync(string connectionId, string label, string key, CancellationToken cancellationToken = default) => Unlocked().SetAsync(connectionId, label, key, cancellationToken);

        public Task RemoveAsync(string connectionId, CancellationToken cancellationToken = default) => Unlocked().RemoveAsync(connectionId, cancellationToken);

        private IKeyStore Unlocked() => Locked ? throw new InvalidOperationException("The keyring is locked") : inner;
    }

    private static List<string?> JsonIds(string keys) =>
        [.. System.Text.Json.JsonDocument.Parse(keys).RootElement.EnumerateArray().Select(key => key.GetProperty("id").GetString())];

    private static async Task SaysItsLockedAsync(Func<Task> action)
    {
        var problem = await Assert.ThrowsAsync<ConnectionException>(action);
        Assert.Equal((ConnectionProblem.KeysUnavailable, "The keyring is locked"), (problem.Problem, problem.Message));
    }

    [Fact]
    public async Task A_keyring_that_stays_locked_is_a_problem_told_and_leaves_no_key_on_the_server()
    {
        var server = Server(Password);
        var keyring = new LockedKeyring(new FileKeyStore(Data));
        var connector = Connector(server, keyring);
        var address = server.Server.BaseAddress.AbsoluteUri;
        var added = await connector.AddAsync("NAS", address, Password, Token);
        using var http = server.CreateClient();
        http.DefaultRequestHeaders.Authorization = new("Bearer", await new FileKeyStore(Data).GetAsync(added.Id, Token));
        Task<string> KeysAsync() => http.GetStringAsync(new Uri("api/v1/auth/keys", UriKind.Relative), Token);
        Assert.Contains(added.KeyId!, await KeysAsync(), StringComparison.Ordinal);
        var before = JsonIds(await KeysAsync());

        keyring.Locked = true;
        await SaysItsLockedAsync(() => connector.OpenAsync(added, Token));
        await SaysItsLockedAsync(() => connector.AddAsync("Again", address, Password, Token));
        await SaysItsLockedAsync(() => connector.RenewKeyAsync(added, Password, Token));

        Assert.Equal(before, JsonIds(await KeysAsync()));
        Assert.Equal([added], connector.Connections);
        // It can be forgotten all the same
        await connector.RemoveAsync(added, Token);
        Assert.Empty(connector.Connections);
    }

    [Fact]
    public async Task A_key_that_was_lost_or_removed_on_the_server_says_so_when_opening()
    {
        var server = Server(Password);
        var keys = new FileKeyStore(Data);
        var connector = Connector(server, keys);
        var added = await connector.AddAsync("NAS", server.Server.BaseAddress.AbsoluteUri, Password, Token);
        await keys.RemoveAsync(added.Id, Token);
        Assert.Equal(ConnectionProblem.Unauthorized, (await Assert.ThrowsAsync<ConnectionException>(() => connector.OpenAsync(added, Token))).Problem);
    }

    [Fact]
    public async Task A_server_that_doesnt_answer_says_so()
    {
        var connector = new ServerConnector(new ConnectionStore(Data), new FileKeyStore(Data));
        var problem = await Assert.ThrowsAsync<ConnectionException>(() => connector.AddAsync("Gone", "http://127.0.0.1:1/", null, Token));
        Assert.Equal(ConnectionProblem.Unreachable, problem.Problem);
        Assert.Empty(connector.Connections);
    }

    [Fact]
    public async Task The_keyring_keeps_keys_by_data_folder_and_connection()
    {
        using var keyring = await SecretServiceKeyStore.TryOpenAsync(Data, cancellationToken: Token);
        Assert.SkipWhen(keyring == null, "No Secret Service on this session's bus; CI runs this in one");
        using var other = await SecretServiceKeyStore.TryOpenAsync(Path.Combine(Temp, "other"), cancellationToken: Token);
        try
        {
            Assert.Null(await keyring!.GetAsync("1", Token));
            await keyring.SetAsync("1", "Naqel test: NAS", "naqel_first", Token);
            await keyring.SetAsync("1", "Naqel test: NAS", "naqel_second", Token);
            Assert.Equal("naqel_second", await keyring.GetAsync("1", Token));
            // Another data folder's Naqel has keys of its own
            Assert.Null(await other!.GetAsync("1", Token));
            await other.SetAsync("1", "Naqel test: other", "naqel_other", Token);
            Assert.Equal("naqel_second", await keyring.GetAsync("1", Token));

            await keyring.RemoveAsync("1", Token);
            Assert.Null(await keyring.GetAsync("1", Token));
            Assert.Equal("naqel_other", await other.GetAsync("1", Token));
        }
        finally
        {
            await keyring!.RemoveAsync("1", Token);
            await other!.RemoveAsync("1", Token);
        }
    }
}
