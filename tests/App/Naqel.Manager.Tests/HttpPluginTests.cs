using System.Text.Json;
using Naqel.Plugins;

namespace Naqel.Manager.Tests;

/// <summary>
/// Naqel.Http as a plugin: its build output loads as an installed plugin, behind site plugins.
/// </summary>
public sealed class HttpPluginTests : IDisposable
{
    private static readonly string Output = Path.Combine(AppContext.BaseDirectory, "http-plugin");

    private readonly string _temp = Path.Combine(Path.GetTempPath(), "NaqelHttpPluginTests", Guid.NewGuid().ToString("N"));

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        try
        {
            Directory.Delete(_temp, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A loaded plugin's assembly stays open until the process ends
        }
    }

    private string Install(string source, string folder)
    {
        var directory = Path.Combine(_temp, "plugins", folder);
        Directory.CreateDirectory(directory);
        foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
        {
            var to = Path.Combine(directory, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(file, to);
        }
        return directory;
    }

    [Fact]
    public void Its_manifest_is_written_from_its_project_for_these_plugin_contracts()
    {
        var manifest = JsonSerializer.Deserialize<PluginManifest>(File.ReadAllText(Path.Combine(Output, PluginManifest.FileName)), new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;

        // The contract from Naqel.Abstractions' build targets, the rest from the project's own properties
        Assert.Equal(Fakes.PluginPackages.Current, manifest.AbstractionsVersion);
        Assert.Equal(("Naqel.Plugin.Http", "HTTP", "Proless"), (manifest.Id, manifest.Name, manifest.Authors));
        // Its version is its own, as its assembly has it
        Assert.StartsWith(System.Reflection.AssemblyName.GetAssemblyName(Path.Combine(Output, manifest.Assembly)).Version!.ToString(3), manifest.Version, StringComparison.Ordinal);
        Assert.Equal("Downloads and uploads over HTTP and HTTPS, with parallel parts and resuming.", manifest.Description);
        Assert.True(File.Exists(Path.Combine(Output, manifest.Assembly)));
    }

    [Fact]
    public async Task It_loads_and_resolves_http_links_after_site_plugins()
    {
        Install(Output, "http");
        var greeting = Install(Path.GetDirectoryName(Fakes.PluginPackages.TestPlugin)!, "greeting");
        File.WriteAllText(Path.Combine(greeting, PluginManifest.FileName),
            JsonSerializer.Serialize(new PluginManifest { Id = "Naqel.TestPlugin", Name = "Test", Version = "1.0.0", AbstractionsVersion = Fakes.PluginPackages.Current, Assembly = "Naqel.TestPlugin.dll" }));

        var set = await new PluginHost(new PluginHostOptions { PluginsDirectory = Path.Combine(_temp, "plugins"), DataDirectory = Path.Combine(_temp, "data") }).LoadAsync(Token);

        Assert.Empty(set.Failures);
        var http = set.Plugins.Single(plugin => plugin.Manifest.Id == "Naqel.Plugin.Http");
        Assert.StartsWith("Naqel.Http/", http.Settings.GetValue("userAgent"), StringComparison.Ordinal);
        Assert.Equal(["GreetingResolver", "HttpSourceResolver"], set.SourceResolvers.Select(resolver => resolver.GetType().Name));
        Assert.True(set.SourceResolvers[1].CanResolve(new Uri("https://example.com/file.zip")));
        Assert.True(Assert.Single(set.TargetResolvers).CanResolve(new Uri("https://example.com/upload/")));
    }

    [Fact]
    public async Task It_translates_everything_it_says_into_arabic_and_german()
    {
        Install(Output, "http");

        var set = await new PluginHost(new PluginHostOptions { PluginsDirectory = Path.Combine(_temp, "plugins"), DataDirectory = Path.Combine(_temp, "data") }).LoadAsync(Token);

        Fakes.PluginTranslationAssert.Complete(set.Plugins.Single(plugin => plugin.Manifest.Id == "Naqel.Plugin.Http"), ["ar", "de"]);
    }
}
