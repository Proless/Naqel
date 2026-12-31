using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Naqel.Application;
using Naqel.Application.Tests.Fakes;
using Naqel.Client;
using Naqel.Contracts;
using Naqel.Files;
using Naqel.Manager.Tests.Fakes;
using Naqel.Plugins;
using Naqel.Server.Access;
using Naqel.Storage;

namespace Naqel.Server.Tests;

/// <summary>
/// Naqel through its contracts, on a real database and real files in a temporary folder: transfers, storage locations,
/// prompts, accounts, plugins and settings, and what survives a restart. They run through <see cref="NaqelClient"/> on a
/// server, which hands everything to the same <see cref="NaqelApp"/> the desktop app runs, so they check the app, the API and
/// the client in one. The server has a password, and the client one of its API keys, as the desktop app has.
/// </summary>
public sealed partial class NaqelContractTests : IAsyncLifetime
{
    private readonly string _temp = Path.Combine(Path.GetTempPath(), "NaqelContractTests", Guid.NewGuid().ToString("N"));
    private readonly List<INaqel> _running = [];

    private readonly Dictionary<INaqel, ServerFactory> _servers = [];

    // What HTTP links lead to, where a test has some
    private FakeWeb? _web;

    private INaqel StartNaqel(NaqelAppOptions options)
    {
        var server = new ServerFactory(options) { Password = "contract-password" };
        var test = server.Server;
        var key = server.Services.GetRequiredService<ServerAccess>().CreateKey("contract tests").Key;
        var client = new NaqelClient(test.BaseAddress, new NaqelClientOptions { CreateHandler = test.CreateHandler, ApiKey = key });
        _servers[client] = server;
        return client;
    }

    private async ValueTask StopNaqelAsync(INaqel naqel)
    {
        await ((NaqelClient)naqel).DisposeAsync();
        if (_servers.Remove(naqel, out var server))
        {
            await server.DisposeAsync();
        }
    }

    /// <summary>The app behind <paramref name="naqel"/>, for what only shows inside it.</summary>
    private NaqelApp AppOf(INaqel naqel) => _servers[naqel].App;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private string Data => Path.Combine(_temp, "data");

    private string Downloads => Path.Combine(_temp, "downloads");

    private static readonly Uri ToDownloads = new("location://downloads/");

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public async ValueTask DisposeAsync()
    {
        foreach (var naqel in _running)
        {
            await StopNaqelAsync(naqel);
        }
        try
        {
            Directory.Delete(_temp, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A loaded plugin's assembly stays open until the process ends
        }
    }

    // What came with the app, where a test puts something there
    private string Included => Path.Combine(_temp, "included");

    private Task<INaqel> StartAsync(bool localFiles = true, IReadOnlyList<PluginSource>? sources = null, IReadOnlyList<string>? plugins = null, string? defaultLocation = null, params BuiltInPlugin[] builtIns) =>
        StartAsync(workFolder: null, workFolderLimit: null, localFiles, sources, plugins, defaultLocation, builtIns);

    private async Task<INaqel> StartAsync(string? workFolder, long? workFolderLimit, bool localFiles = true, IReadOnlyList<PluginSource>? sources = null, IReadOnlyList<string>? plugins = null, string? defaultLocation = null, params BuiltInPlugin[] builtIns)
    {
        var options = new NaqelAppOptions
        {
            DataDirectory = Data,
            LocalFiles = localFiles,
            Plugins = plugins ?? [],
            IncludedPlugins = Included,
            DefaultLocation = defaultLocation,
            WorkFolder = workFolder,
            WorkFolderLimit = workFolderLimit,
            DefaultPluginSources = sources ?? [],
            ProgressInterval = TimeSpan.FromMilliseconds(20),
            Version = "1.2.3-test",
            Web = _web,
            // Not the one of whoever runs the tests
            FirefoxProfiles = []
        };
        foreach (var builtIn in builtIns)
        {
            options.BuiltIns.Add(builtIn);
        }
        var naqel = StartNaqel(options);
        _running.Add(naqel);
        return naqel;
    }

    private async Task StopAsync(INaqel naqel)
    {
        _running.Remove(naqel);
        await StopNaqelAsync(naqel);
    }

    private static Task<LocationInfo> FolderAsync(INaqel naqel, string name, string path) =>
        naqel.Locations.AddAsync(new AddLocationRequest(name, NaqelApp.FolderKind) { Settings = new Dictionary<string, string> { ["path"] = path } }, Token);

    private string WriteFile(string path, string content)
    {
        var full = Path.Combine(_temp, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content);
        return full;
    }

    // The lines of a file the plugin may be writing to at that moment, which on Windows can't be opened as usual then
    private static string[] LinesOf(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(file);
        return reader.ReadToEnd().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
    }

    private static async Task<NaqelErrorCode> CodeOfAsync(Func<Task> operation) => (await Assert.ThrowsAsync<NaqelException>(operation)).Code;

    private static async Task<string?> KeyOfAsync(Func<Task> operation) => (await Assert.ThrowsAsync<NaqelException>(operation)).Key;

    // What a transfer writes is flushed to the disk, which takes seconds each time while others keep the disk busy, as in CI on Windows
    private static async Task CompletedAsync(INaqel naqel, string transferId)
    {
        TransferInfo? transfer = null;
        await Eventually.Async(() => (transfer = naqel.Transfers.GetAsync(transferId, Token).Result).State == TransferStatus.Completed,
            () => $"transfer {transferId} completed, which is {transfer?.State} after {transfer?.Progress.Transferred} bytes: {transfer?.Error?.Message ?? "no error"}", TimeSpan.FromMinutes(1));
    }

    // A plugin in the plugins folder, as the catalog leaves it after installing
    private void InstallTestPlugin(string id = "Naqel.TestPlugin", string? abstractions = null, string? homePage = null)
    {
        var directory = Path.Combine(Data, "plugins", id);
        Directory.CreateDirectory(directory);
        File.Copy(PluginPackages.TestPlugin, Path.Combine(directory, "Naqel.TestPlugin.dll"));
        var manifest = new PluginManifest { Id = id, Name = "Test plugin", Version = "1.0.0", ApiVersion = abstractions ?? PluginPackages.Current, Assembly = "Naqel.TestPlugin.dll", HomePage = homePage, License = "MIT" };
        File.WriteAllText(Path.Combine(directory, PluginManifest.FileName), JsonSerializer.Serialize(manifest));
    }

    private async Task<List<string>> DatabaseColumnAsync(string sql)
    {
        await using var connection = new SqliteConnection($"Data Source={Path.Combine(Data, "naqel.db")};Pooling=False");
        await connection.OpenAsync(Token);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        var values = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(Token);
        while (await reader.ReadAsync(Token))
        {
            values.Add(reader.GetString(0));
        }
        return values;
    }
}
