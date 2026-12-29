using System.IO.Compression;
using System.Text.Json;
using Naqel.Manager.Tests.Fakes;
using Naqel.Plugins;
using NuGet.Packaging.Signing;

namespace Naqel.Manager.Tests;

/// <summary>
/// The plugin catalog against a folder of NuGet packages: searching, installing, updating and removing, which take
/// effect when the plugin host loads next, and refusing packages that aren't plugins this Naqel can load.
/// </summary>
public sealed class PluginCatalogTests : IDisposable
{
    private readonly string _temp = Path.Combine(Path.GetTempPath(), "NaqelCatalogTests", Guid.NewGuid().ToString("N"));

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private string Feed => Path.Combine(_temp, "feed");

    private string Plugins => Path.Combine(_temp, "plugins");

    private string Data => Path.Combine(_temp, "data");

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

    private PluginCatalog Catalog() => new(Plugins, [Feed]);

    private Task<PluginSet> LoadAsync() => new PluginHost(new PluginHostOptions { PluginsDirectory = Plugins, DataDirectory = Data }).LoadAsync(Token);

    [Fact]
    public async Task A_search_lists_the_plugins_of_a_source_and_whether_they_fit()
    {
        PluginPackages.Write(Feed, "Acme.Greeting", "1.0.0");
        PluginPackages.Write(Feed, "Acme.Greeting", "1.2.0");
        PluginPackages.Write(Feed, "Acme.Future", "2.0.0", abstractions: PluginPackages.NextMajor);
        PluginPackages.Write(Feed, "Acme.Library", "1.0.0", tagged: false);

        var all = (await Catalog().SearchAsync(cancellationToken: Token)).Entries;
        var some = (await Catalog().SearchAsync("greeting", Token)).Entries;

        Assert.Equal(["Acme.Future", "Acme.Greeting"], all.Select(entry => entry.Id).Order(StringComparer.Ordinal));
        var greeting = all.Single(entry => entry.Id == "Acme.Greeting");
        Assert.Equal("1.2.0", greeting.Version);
        Assert.True(greeting.Compatible);
        Assert.False(all.Single(entry => entry.Id == "Acme.Future").Compatible);
        Assert.Equal(Feed, greeting.Source);
        Assert.Equal(["Acme.Greeting"], some.Select(entry => entry.Id));
    }

    [Fact]
    public async Task A_plugins_category_is_read_from_its_tags_in_a_source_and_its_manifest_once_installed_also_one_Naqel_doesnt_know()
    {
        PluginPackages.Write(Feed, "Acme.Disk", "1.0.0", category: PluginCategories.Storage);
        PluginPackages.Write(Feed, "Acme.None", "1.0.0");
        PluginPackages.Write(Feed, "Acme.Other", "1.0.0", category: "teleport");
        var catalog = Catalog();

        var found = (await catalog.SearchAsync(cancellationToken: Token)).Entries;
        foreach (var entry in found)
        {
            await catalog.InstallAsync(entry.Id, cancellationToken: Token);
        }
        PluginCatalog.ApplyPending(Plugins);

        (string, string?)[] expected = [("Acme.Disk", "storage"), ("Acme.None", null), ("Acme.Other", "teleport")];
        Assert.Equal(expected, found.OrderBy(entry => entry.Id, StringComparer.Ordinal).Select(entry => (entry.Id, entry.Category)));
        Assert.Equal(expected, catalog.Installed.Select(manifest => (manifest.Id, manifest.Category)));
    }

    [Fact]
    public async Task A_search_lists_the_newest_version_whatever_order_the_disk_has_them_in()
    {
        // Enough of them that some come in the wrong order on any disk
        foreach (var i in Enumerable.Range(0, 20))
        {
            PluginPackages.Write(Feed, $"Acme.Plugin{i}", "1.0.0");
            PluginPackages.Write(Feed, $"Acme.Plugin{i}", "1.10.0");
            PluginPackages.Write(Feed, $"Acme.Plugin{i}", "1.9.0");
        }

        var all = (await Catalog().SearchAsync(cancellationToken: Token)).Entries;

        Assert.Equal(20, all.Count);
        Assert.All(all, entry => Assert.Equal("1.10.0", entry.Version));
    }

    [Fact]
    public async Task An_installed_plugin_loads_on_the_next_start()
    {
        PluginPackages.Write(Feed, "Acme.Greeting", "1.0.0");
        var catalog = Catalog();

        var (manifest, _) = await catalog.InstallAsync("Acme.Greeting", cancellationToken: Token);

        Assert.Equal("1.0.0", manifest.Version);
        Assert.Equal([new PendingPluginChange("Acme.Greeting", "1.0.0")], catalog.Pending);
        Assert.Empty(catalog.Installed);

        var set = await LoadAsync();

        Assert.Equal(["Acme.Greeting"], set.Plugins.Select(plugin => plugin.Manifest.Id));
        Assert.Single(set.SourceResolvers);
        Assert.Empty(catalog.Pending);
        Assert.Equal(["Acme.Greeting"], catalog.Installed.Select(installed => installed.Id));
    }

    [Fact]
    public async Task What_an_interrupted_install_left_isnt_pending_and_goes_on_the_next_start()
    {
        PluginPackages.Write(Feed, "Acme.Greeting", "1.0.0");
        var catalog = Catalog();
        await catalog.InstallAsync("Acme.Greeting", cancellationToken: Token);
        var left = Path.Combine(Plugins, ".pending", "Acme.Other.staging");
        Directory.CreateDirectory(left);
        File.WriteAllText(Path.Combine(left, "Acme.Other.dll"), "half");

        Assert.Equal([new PendingPluginChange("Acme.Greeting", "1.0.0")], catalog.Pending);
        PluginCatalog.ApplyPending(Plugins);

        Assert.False(Directory.Exists(left));
        Assert.Empty(catalog.Pending);
        Assert.Equal(["Acme.Greeting"], catalog.Installed.Select(installed => installed.Id));
    }

    [Fact]
    public async Task An_install_that_fails_leaves_nothing_behind()
    {
        PluginPackages.Write(Feed, "Acme.Greeting", "1.0.0");
        // A file where the plugin's folder goes, so moving it there fails once everything is staged
        var pending = Path.Combine(Plugins, ".pending");
        Directory.CreateDirectory(pending);
        File.WriteAllText(Path.Combine(pending, "Acme.Greeting"), "in the way");

        await Assert.ThrowsAnyAsync<IOException>(() => Catalog().InstallAsync("Acme.Greeting", cancellationToken: Token));

        Assert.Empty(Directory.GetDirectories(pending));
    }

    [Fact]
    public async Task Updating_a_plugin_replaces_it_and_keeps_its_data()
    {
        PluginPackages.Write(Feed, "Acme.Greeting", "1.0.0");
        PluginPackages.Write(Feed, "Acme.Greeting", "2.0.0");
        var catalog = Catalog();
        await catalog.InstallAsync("Acme.Greeting", "1.0.0", cancellationToken: Token);
        // Installed as on a start, without loading it: a loaded plugin's files stay in use until its process ends
        PluginCatalog.ApplyPending(Plugins);
        Assert.Equal("1.0.0", Assert.Single(catalog.Installed).Version);
        var kept = Path.Combine(Data, "Acme.Greeting", "cache.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(kept)!);
        File.WriteAllText(kept, "mine");

        await catalog.InstallAsync("Acme.Greeting", cancellationToken: Token);
        var set = await LoadAsync();

        Assert.Equal("2.0.0", Assert.Single(set.Plugins).Manifest.Version);
        Assert.Equal("mine", File.ReadAllText(kept));
    }

    [Fact]
    public async Task A_removed_plugin_is_gone_on_the_next_start_and_its_data_stays()
    {
        PluginPackages.Write(Feed, "Acme.Greeting", "1.0.0");
        var catalog = Catalog();
        await catalog.InstallAsync("Acme.Greeting", cancellationToken: Token);
        PluginCatalog.ApplyPending(Plugins);
        Directory.CreateDirectory(Path.Combine(Data, "Acme.Greeting"));

        catalog.Remove("Acme.Greeting");

        Assert.Equal([new PendingPluginChange("Acme.Greeting", null)], catalog.Pending);
        Assert.True(catalog.Pending[0].IsRemoval);
        var set = await LoadAsync();
        Assert.Empty(set.Plugins);
        Assert.Empty(catalog.Installed);
        Assert.True(Directory.Exists(Path.Combine(Data, "Acme.Greeting")));
        Assert.Throws<KeyNotFoundException>(() => catalog.Remove("Acme.Greeting"));
    }

    [Fact]
    public async Task A_change_to_a_plugin_whose_files_are_in_use_waits_for_a_later_start_and_leaves_it_whole()
    {
        // Only Windows keeps files that are in use from being moved
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Files in use only block moves on Windows");
        PluginPackages.Write(Feed, "Acme.Greeting", "1.0.0");
        PluginPackages.Write(Feed, "Acme.Greeting", "2.0.0");
        var catalog = Catalog();
        await catalog.InstallAsync("Acme.Greeting", "1.0.0", cancellationToken: Token);
        PluginCatalog.ApplyPending(Plugins);
        await catalog.InstallAsync("Acme.Greeting", "2.0.0", cancellationToken: Token);

        IReadOnlyList<string> left;
        using (File.Open(Path.Combine(Plugins, "Acme.Greeting", "Naqel.TestPlugin.dll"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            left = PluginCatalog.ApplyPending(Plugins);
        }

        Assert.Equal(["Acme.Greeting"], left);
        Assert.Equal("1.0.0", Assert.Single(catalog.Installed).Version);
        Assert.True(File.Exists(Path.Combine(Plugins, "Acme.Greeting", "Naqel.TestPlugin.dll")));
        Assert.Equal([new PendingPluginChange("Acme.Greeting", "2.0.0")], catalog.Pending);

        Assert.Empty(PluginCatalog.ApplyPending(Plugins));
        Assert.Equal("2.0.0", Assert.Single(catalog.Installed).Version);
    }

    [Fact]
    public async Task Removing_a_plugin_that_waits_to_be_installed_drops_the_install()
    {
        PluginPackages.Write(Feed, "Acme.Greeting", "1.0.0");
        var catalog = Catalog();
        await catalog.InstallAsync("Acme.Greeting", cancellationToken: Token);

        catalog.Remove("Acme.Greeting");

        Assert.Empty(catalog.Pending);
        Assert.Empty((await LoadAsync()).Plugins);
    }

    [Theory]
    [InlineData(".pending")]
    [InlineData(".trash")]
    [InlineData("..")]
    [InlineData("../outside")]
    [InlineData("..\\outside")]
    [InlineData("Acme.Greeting/../../outside")]
    public async Task What_isnt_a_plugins_id_names_no_folder_to_remove(string id)
    {
        PluginPackages.Write(Feed, "Acme.Greeting", "1.0.0");
        var catalog = Catalog();
        await catalog.InstallAsync("Acme.Greeting", cancellationToken: Token);
        Directory.CreateDirectory(Path.Combine(Plugins, ".trash"));
        var outside = Path.Combine(_temp, "outside", "important.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(outside)!);
        await File.WriteAllTextAsync(outside, "x", Token);

        Assert.Throws<KeyNotFoundException>(() => catalog.Remove(id));
        Assert.False(PluginCatalog.ApplyPending(Plugins, id));

        // Nor as a change left waiting for the next start
        await File.WriteAllTextAsync(Path.Combine(Plugins, ".pending", ".pending.remove"), "", Token);
        Assert.Empty(PluginCatalog.ApplyPending(Plugins));
        Assert.True(File.Exists(outside));
        Assert.Equal("Acme.Greeting", Assert.Single(catalog.Installed).Id);
        await Assert.ThrowsAsync<KeyNotFoundException>(() => catalog.InstallAsync(id, cancellationToken: Token));
    }

    [Theory]
    [InlineData("no-manifest")]
    [InlineData("other-contract")]
    [InlineData("other-id")]
    [InlineData("no-assembly")]
    [InlineData("escaping-file")]
    public async Task A_package_that_isnt_a_plugin_this_Naqel_can_load_is_refused(string problem)
    {
        PluginPackages.Write(Feed, "Acme.Bad", "1.0.0",
            manifest: problem != "no-manifest",
            abstractions: problem == "other-contract" ? PluginPackages.NextMajor : null,
            manifestId: problem == "other-id" ? "Acme.Other" : null,
            includeAssembly: problem != "no-assembly",
            extraFiles: problem == "escaping-file" ? new Dictionary<string, byte[]> { ["plugin/../../evil.dll"] = [1] } : null);
        var catalog = Catalog();

        await Assert.ThrowsAsync<InvalidDataException>(() => catalog.InstallAsync("Acme.Bad", cancellationToken: Token));

        Assert.Empty(catalog.Pending);
        Assert.False(File.Exists(Path.Combine(_temp, "evil.dll")));
        Assert.False(File.Exists(Path.Combine(Plugins, "evil.dll")));
    }

    [Fact]
    public async Task A_search_offers_the_newest_version_this_Naqel_supports_when_the_newest_needs_newer_contracts()
    {
        PluginPackages.Write(Feed, "Acme.Greeting", "1.0.0");
        PluginPackages.Write(Feed, "Acme.Greeting", "1.1.0");
        PluginPackages.Write(Feed, "Acme.Greeting", "2.0.0", abstractions: PluginPackages.NextMinor);
        PluginPackages.Write(Feed, "Acme.Later", "1.0.0", abstractions: PluginPackages.NextMinor);

        var found = (await Catalog().SearchAsync(cancellationToken: Token)).Entries;

        var greeting = Assert.Single(found, entry => entry.Id == "Acme.Greeting");
        Assert.Equal(("1.1.0", true), (greeting.Version, greeting.Compatible));
        // None fits: the newest is offered, as not built for this Naqel
        var later = Assert.Single(found, entry => entry.Id == "Acme.Later");
        Assert.Equal(("1.0.0", false), (later.Version, later.Compatible));
    }

    [Fact]
    public async Task A_package_or_version_no_source_has_isnt_found()
    {
        PluginPackages.Write(Feed, "Acme.Greeting", "1.0.0");
        var catalog = Catalog();

        await Assert.ThrowsAsync<KeyNotFoundException>(() => catalog.InstallAsync("Acme.Missing", cancellationToken: Token));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => catalog.InstallAsync("Acme.Greeting", "9.0.0", cancellationToken: Token));
    }

    private string Bundled => Path.Combine(_temp, "bundled");

    [Fact]
    public async Task A_bundled_plugin_is_installed_once_and_one_the_user_removed_isnt_installed_again()
    {
        PluginPackages.Write(Bundled, "Acme.Greeting", "1.0.0");
        var catalog = Catalog();

        var first = await catalog.InstallBundledAsync(Bundled, new Dictionary<string, string>(), Token);
        PluginCatalog.ApplyPending(Plugins);
        var again = await catalog.InstallBundledAsync(Bundled, first, Token);
        catalog.Remove("Acme.Greeting");
        PluginCatalog.ApplyPending(Plugins);
        var afterRemoving = await catalog.InstallBundledAsync(Bundled, again, Token);

        Assert.Equal("1.0.0", first["Acme.Greeting"]);
        Assert.Empty(catalog.Pending);
        Assert.Empty(catalog.Installed);
        Assert.Equal("1.0.0", afterRemoving["Acme.Greeting"]);
    }

    [Fact]
    public async Task A_newer_bundled_version_updates_one_installed_but_never_an_older_one_over_the_users_newer()
    {
        PluginPackages.Write(Bundled, "Acme.Greeting", "1.0.0");
        PluginPackages.Write(Feed, "Acme.Other", "3.0.0");
        var catalog = Catalog();
        var offered = await catalog.InstallBundledAsync(Bundled, new Dictionary<string, string>(), Token);
        await catalog.InstallAsync("Acme.Other", cancellationToken: Token);
        PluginCatalog.ApplyPending(Plugins);

        // A newer Naqel brings a newer version of one, and an older version of one the user installed
        PluginPackages.Write(Bundled, "Acme.Greeting", "2.0.0");
        PluginPackages.Write(Bundled, "Acme.Other", "2.0.0");
        offered = await catalog.InstallBundledAsync(Bundled, offered, Token);
        PluginCatalog.ApplyPending(Plugins);

        var installed = catalog.Installed.ToDictionary(manifest => manifest.Id, manifest => manifest.Version);
        Assert.Equal("2.0.0", installed["Acme.Greeting"]);
        Assert.Equal("3.0.0", installed["Acme.Other"]);
        Assert.Equal(("2.0.0", "2.0.0"), (offered["Acme.Greeting"], offered["Acme.Other"]));
    }

    [Fact]
    public async Task A_bundled_plugin_built_anew_in_the_same_version_is_installed_again_but_never_over_the_users_choice()
    {
        static Dictionary<string, byte[]> Readme(string text) => new() { ["plugin/readme.txt"] = System.Text.Encoding.UTF8.GetBytes(text) };
        PluginPackages.Write(Bundled, "Acme.Greeting", "1.0.0", extraFiles: Readme("first"));
        PluginPackages.Write(Bundled, "Acme.Other", "1.0.0");
        PluginPackages.Write(Feed, "Acme.Other", "2.0.0");
        var catalog = Catalog();
        var offered = await catalog.InstallBundledAsync(Bundled, new Dictionary<string, string>(), Token);
        PluginCatalog.ApplyPending(Plugins);
        var readme = Path.Combine(Plugins, "Acme.Greeting", "readme.txt");

        // The same package again changes nothing
        PluginPackages.Write(Bundled, "Acme.Greeting", "1.0.0", extraFiles: Readme("first"));
        offered = await catalog.InstallBundledAsync(Bundled, offered, Token);
        Assert.Empty(catalog.Pending);

        // Built anew in the same version, such as on a server that follows the code: a file changed, then one went
        PluginPackages.Write(Bundled, "Acme.Greeting", "1.0.0", extraFiles: Readme("second"));
        offered = await catalog.InstallBundledAsync(Bundled, offered, Token);
        Assert.Equal([new PendingPluginChange("Acme.Greeting", "1.0.0")], catalog.Pending);
        PluginCatalog.ApplyPending(Plugins);
        Assert.Equal("second", File.ReadAllText(readme));
        PluginPackages.Write(Bundled, "Acme.Greeting", "1.0.0");
        offered = await catalog.InstallBundledAsync(Bundled, offered, Token);
        PluginCatalog.ApplyPending(Plugins);
        Assert.False(File.Exists(readme));

        // Never over the user's newer version, nor one the user removed
        await catalog.InstallAsync("Acme.Other", "2.0.0", Feed, Token);
        catalog.Remove("Acme.Greeting");
        PluginCatalog.ApplyPending(Plugins);
        PluginPackages.Write(Bundled, "Acme.Greeting", "1.0.0", extraFiles: Readme("third"));
        PluginPackages.Write(Bundled, "Acme.Other", "1.0.0", extraFiles: Readme("other"));
        await catalog.InstallBundledAsync(Bundled, offered, Token);
        Assert.Empty(catalog.Pending);
        Assert.Equal([("Acme.Other", "2.0.0")], catalog.Installed.Select(manifest => (manifest.Id, manifest.Version)));
    }

    [Fact]
    public async Task A_bundled_plugin_replaces_one_installed_for_other_contracts_even_in_the_same_version()
    {
        PluginPackages.Write(Bundled, "Acme.Greeting", "1.0.0");
        var catalog = Catalog();
        var offered = await catalog.InstallBundledAsync(Bundled, new Dictionary<string, string>(), Token);
        PluginCatalog.ApplyPending(Plugins);
        // Installed by an older Naqel, whose plugins were built for other contracts
        var manifestPath = Path.Combine(Plugins, "Acme.Greeting", PluginManifest.FileName);
        var old = PluginHost.ReadManifest(Path.GetDirectoryName(manifestPath)!) with { AbstractionsVersion = PluginPackages.PreviousMajor };
        File.WriteAllText(manifestPath, JsonSerializer.Serialize(old));

        await catalog.InstallBundledAsync(Bundled, offered, Token);
        PluginCatalog.ApplyPending(Plugins);

        var installed = Assert.Single(catalog.Installed);
        Assert.Equal(("1.0.0", PluginPackages.Current), (installed.Version, installed.AbstractionsVersion));
    }

    [Fact]
    public async Task Without_its_folder_no_bundled_plugin_is_installed()
    {
        var offered = await Catalog().InstallBundledAsync(Bundled, new Dictionary<string, string> { ["Acme.Greeting"] = "1.0.0" }, Token);

        Assert.Equal(["Acme.Greeting"], offered.Keys);
        Assert.Empty(Catalog().Pending);
    }

    [Fact]
    public async Task One_that_comes_with_naqel_replaces_its_folder_when_that_cant_be_read_but_isnt_installed_again_once_removed()
    {
        var folder = Path.Combine(_temp, "bundled");
        PluginPackages.Write(folder, "Naqel.Plugin.Broken", "1.0.0");
        PluginPackages.Write(folder, "Naqel.Plugin.Removed", "1.0.0");
        var catalog = Catalog();
        var offered = await catalog.InstallBundledAsync(folder, new Dictionary<string, string>(), Token);
        PluginCatalog.ApplyPending(Plugins);
        File.Delete(Path.Combine(Plugins, "Naqel.Plugin.Broken", PluginManifest.FileName));
        Directory.Delete(Path.Combine(Plugins, "Naqel.Plugin.Removed"), recursive: true);

        await catalog.InstallBundledAsync(folder, offered, Token);
        PluginCatalog.ApplyPending(Plugins);

        Assert.Equal(["Naqel.Plugin.Broken"], catalog.Installed.Select(manifest => manifest.Id));
    }

    // A folder that stands in for nuget.org, whose packages say who owns them as nuget.org itself does
    private string NuGetOrg => Path.Combine(_temp, "nuget.org");

    private PluginCatalog WithNuGetOrg(string? bundled = null) => new(Plugins, [Feed, NuGetOrg], bundled) { IsNuGetOrg = source => source == NuGetOrg };

    [Theory]
    [InlineData("signed", null)]
    [InlineData("unsigned", "it isn't signed")]
    [InlineData("signed by another", "another signed it")]
    [InlineData("changed since", "")]
    public async Task A_source_that_signs_its_packages_is_taken_at_its_word_only_for_those_it_signed(string how, string? refusal)
    {
        using var its = Certificate();
        using var anothers = Certificate();
        var certificates = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { its.GetCertHashString(System.Security.Cryptography.HashAlgorithmName.SHA256) };
        var package = PluginPackages.Write(Feed, "Acme.Greeting", "1.0.0");
        if (how != "unsigned")
        {
            await SignAsync(package, how == "signed by another" ? anothers : its);
        }
        if (how == "changed since")
        {
            // One byte of the assembly, which its ZIP file doesn't notice as it's opened
            var content = await File.ReadAllBytesAsync(package, Token);
            content[content.Length / 3] ^= 1;
            await File.WriteAllBytesAsync(package, content, Token);
        }
        var catalog = new PluginCatalog(Plugins, [Feed])
        {
            CertificatesOf = (_, _) => Task.FromResult<IReadOnlySet<string>?>(certificates)
        };

        if (refusal == null)
        {
            Assert.Equal("Acme.Greeting", (await catalog.InstallAsync("Acme.Greeting", cancellationToken: Token)).Manifest.Id);
            return;
        }
        var refused = await Assert.ThrowsAsync<InvalidDataException>(() => catalog.InstallAsync("Acme.Greeting", cancellationToken: Token));
        Assert.StartsWith($"The package Acme.Greeting isn't as {Feed} signed it: {refusal}", refused.Message, StringComparison.Ordinal);
        Assert.False(Directory.Exists(Path.Combine(Plugins, ".pending", "Acme.Greeting")));
    }

    [Fact]
    public async Task A_folder_says_nothing_of_signing_so_its_packages_need_no_signature()
    {
        Assert.Null(await PackageSignature.CertificatesOfAsync(Feed, Token));
    }

    private static System.Security.Cryptography.X509Certificates.X509Certificate2 Certificate()
    {
        using var key = System.Security.Cryptography.RSA.Create(2048);
        var request = new System.Security.Cryptography.X509Certificates.CertificateRequest("CN=A feed", key, System.Security.Cryptography.HashAlgorithmName.SHA256, System.Security.Cryptography.RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new System.Security.Cryptography.X509Certificates.X509EnhancedKeyUsageExtension([new System.Security.Cryptography.Oid("1.3.6.1.5.5.7.3.3")], critical: false));
        return request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
    }

    // As a feed signs a package it was given
    private static async Task SignAsync(string package, System.Security.Cryptography.X509Certificates.X509Certificate2 certificate)
    {
        var signed = package + ".signed";
        using (var request = new RepositorySignPackageRequest(certificate, NuGet.Common.HashAlgorithmName.SHA256, NuGet.Common.HashAlgorithmName.SHA256, new Uri("https://feed.test/v3/index.json"), ["Acme"]))
        using (var options = SigningOptions.CreateFromFilePaths(package, signed, overwrite: true, new X509SignatureProvider(timestampProvider: null), NuGet.Common.NullLogger.Instance))
        {
            await SigningUtility.SignAsync(options, request, Token);
        }
        File.Move(signed, package, overwrite: true);
    }

    [Theory]
    [InlineData("https://api.nuget.org/v3/index.json", true)]
    [InlineData("http://api.nuget.org/v3/index.json", false)]
    [InlineData("https://api.nuget.org.example.com/v3/index.json", false)]
    [InlineData("https://nuget.example.com/api.nuget.org", false)]
    [InlineData("/srv/feed", false)]
    public void Only_nuget_org_itself_is_taken_for_it(string source, bool isIt) => Assert.Equal(isIt, Catalog().IsNuGetOrg(source));

    [Fact]
    public async Task Who_owns_a_plugin_is_only_what_nuget_org_says()
    {
        PluginPackages.Write(Feed, "Acme.Claims", "1.0.0", owners: "Proless");
        PluginPackages.Write(NuGetOrg, "Acme.Greeting", "1.0.0", owners: "Acme, Friends", homePage: "https://example.test/greeting", license: "MIT");
        PluginPackages.Write(NuGetOrg, "Acme.Nobody", "1.0.0", homePage: "ftp://example.test/");

        var found = (await WithNuGetOrg().SearchAsync(cancellationToken: Token)).Entries.ToDictionary(entry => entry.Id);
        var (_, publishers) = await WithNuGetOrg().InstallAsync("Acme.Greeting", cancellationToken: Token);

        Assert.Empty(found["Acme.Claims"].Owners);
        Assert.Equal([Feed], found["Acme.Claims"].Publishers);
        Assert.Equal(["Acme", "Friends"], found["Acme.Greeting"].Owners);
        Assert.Equal(["nuget.org/acme", "nuget.org/friends"], publishers);
        Assert.Equal(publishers, found["Acme.Greeting"].Publishers);
        Assert.Equal(("https://example.test/greeting", "MIT"), (found["Acme.Greeting"].HomePage?.OriginalString, found["Acme.Greeting"].License));
        Assert.Empty(found["Acme.Nobody"].Publishers);
        Assert.Null(found["Acme.Nobody"].HomePage);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Plugins_are_found_among_a_feeds_other_packages_whatever_theyre_called(bool knowsTypes)
    {
        using var feed = new FakeFeed(knowsTypes, ["Greetings", "naqel.plugin.of.somebody", "Zzz"]);
        var catalog = new PluginCatalog(Plugins, [feed.Index]);

        var all = await catalog.SearchAsync(cancellationToken: Token);
        var some = await catalog.SearchAsync("greet", Token);

        Assert.Equal(["Greetings", "naqel.plugin.of.somebody", "Zzz"], all.Entries.Select(entry => entry.Id));
        Assert.All(all.Entries, entry => Assert.False(entry.Origin.Official));
        Assert.Equal(["Greetings"], some.Entries.Select(entry => entry.Id));
    }

    [Theory]
    [InlineData(true, "Proless", true)]
    [InlineData(true, "Somebody", false)]
    [InlineData(true, null, false)]
    [InlineData(false, "Proless", false)]
    public async Task A_plugin_is_naqels_own_by_who_its_from_never_by_its_name(bool fromNuGetOrg, string? owners, bool own)
    {
        Directory.CreateDirectory(Feed);
        Directory.CreateDirectory(NuGetOrg);
        PluginPackages.Write(fromNuGetOrg ? NuGetOrg : Feed, "Naqel.Plugin.Http", "9.0.0", owners: owners);
        var catalog = WithNuGetOrg();

        var found = Assert.Single((await catalog.SearchAsync(cancellationToken: Token)).Entries);
        await catalog.InstallAsync("Naqel.Plugin.Http", cancellationToken: Token);
        PluginCatalog.ApplyPending(Plugins);

        Assert.Equal((own, own), (found.Origin.Official, catalog.OriginOf("Naqel.Plugin.Http")?.Official));
    }

    [Fact]
    public async Task An_installed_plugin_is_only_updated_from_who_its_from_unless_another_source_is_chosen()
    {
        // Another's newer one of the same id, in a source searched before nuget.org
        PluginPackages.Write(Feed, "Acme.Greeting", "9.0.0");
        PluginPackages.Write(NuGetOrg, "Acme.Greeting", "1.0.0", owners: "acme");
        PluginPackages.Write(NuGetOrg, "Acme.Greeting", "2.0.0", owners: "acme");
        var catalog = WithNuGetOrg();
        await catalog.InstallAsync("Acme.Greeting", "1.0.0", NuGetOrg, Token);

        var update = await catalog.FindUpdateAsync("Acme.Greeting", "1.0.0", Token);
        var (updated, _) = await catalog.InstallAsync("Acme.Greeting", cancellationToken: Token);
        await Assert.ThrowsAsync<KeyNotFoundException>(() => catalog.InstallAsync("Acme.Greeting", "9.0.0", cancellationToken: Token));
        var (chosen, _) = await catalog.InstallAsync("Acme.Greeting", "9.0.0", Feed, Token);

        Assert.Equal(("2.0.0", NuGetOrg), (update?.Version, update?.Source));
        Assert.Equal(("2.0.0", "9.0.0"), (updated.Version, chosen.Version));
        Assert.Equal([Feed], catalog.OriginOf("Acme.Greeting")?.Publishers);
        // Owned by someone else by now, it's no update either
        PluginPackages.Write(NuGetOrg, "Acme.Greeting", "3.0.0", owners: "somebody");
        await catalog.InstallAsync("Acme.Greeting", "3.0.0", NuGetOrg, Token);
        PluginPackages.Write(NuGetOrg, "Acme.Greeting", "4.0.0", owners: "acme");
        Assert.Null(await catalog.FindUpdateAsync("Acme.Greeting", "3.0.0", Token));
    }

    [Theory]
    [InlineData("folder")]
    [InlineData("whats-in-a-folder")]
    [InlineData("package")]
    [InlineData("extracted-package")]
    public async Task A_plugin_is_installed_from_a_file(string kind)
    {
        var extra = new Dictionary<string, byte[]> { ["locales/de.json"] = "{}"u8.ToArray(), ["Naqel.Abstractions.dll"] = [1], [PluginOrigin.FileName] = "{\"Official\":true}"u8.ToArray() };
        var package = PluginPackages.Write(Path.Combine(_temp, "own"), "My.Plugin", "1.2.0", extraFiles: extra.ToDictionary(file => "plugin/" + file.Key, file => file.Value));
        await using Stream content = kind switch
        {
            "folder" => PluginPackages.Zip("My.Plugin", "1.2.0", "net10.0/", extraFiles: extra),
            "whats-in-a-folder" => PluginPackages.Zip("My.Plugin", "1.2.0", extraFiles: extra),
            "package" => File.OpenRead(package),
            _ => InFolder(package)
        };
        var catalog = Catalog();

        using (var file = await catalog.OpenAsync(content, Token))
        {
            await catalog.InstallAsync(file, Token);
        }
        var set = await LoadAsync();

        var plugin = Assert.Single(set.Plugins).Manifest;
        Assert.Equal(("My.Plugin", "1.2.0"), (plugin.Id, plugin.Version));
        // As its folder is, but for the contracts, which Naqel has itself, and where it says it's from
        Assert.Equal([".origin.json", "Naqel.TestPlugin.dll", "locales/de.json", "plugin.json"],
            Directory.GetFiles(Path.Combine(Plugins, "My.Plugin"), "*", SearchOption.AllDirectories).Select(file => Path.GetRelativePath(Path.Combine(Plugins, "My.Plugin"), file).Replace('\\', '/')).Order(StringComparer.Ordinal));
        Assert.Equal((false, true), (catalog.OriginOf("My.Plugin")!.Official, catalog.OriginOf("My.Plugin")!.Local));
        Assert.Empty(Directory.GetFileSystemEntries(Path.Combine(Plugins, ".pending")));
    }

    // A package as it's extracted, in a folder that's a ZIP file of its own
    private static MemoryStream InFolder(string package)
    {
        var content = new MemoryStream();
        using (var from = ZipFile.OpenRead(package))
        using (var zip = new ZipArchive(content, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var entry in from.Entries)
            {
                using var input = entry.Open();
                using var output = zip.CreateEntry("My.Plugin.1.2.0/" + entry.FullName).Open();
                input.CopyTo(output);
            }
        }
        content.Position = 0;
        return content;
    }

    [Theory]
    [InlineData("no-zip", "neither a NuGet package nor a ZIP file")]
    [InlineData("no-manifest", "no plugin.json")]
    [InlineData("other-contract", "incompatible")]
    [InlineData("path-as-id", "isn't a plugin's id")]
    [InlineData("no-version", "needs a version")]
    [InlineData("escaping-file", "outside its plugin folder")]
    public async Task A_file_that_isnt_a_plugin_this_Naqel_can_load_is_refused_and_leaves_nothing(string problem, string said)
    {
        await using Stream content = problem switch
        {
            "no-zip" => new MemoryStream([1, 2, 3]),
            "no-manifest" => InFolder(PluginPackages.Write(Path.Combine(_temp, "own"), "My.Plugin", "1.2.0", manifest: false)),
            "other-contract" => PluginPackages.Zip("My.Plugin", abstractions: PluginPackages.NextMajor),
            "path-as-id" => PluginPackages.Zip("../evil"),
            "no-version" => PluginPackages.Zip("My.Plugin", ""),
            _ => PluginPackages.Zip("My.Plugin", extraFiles: new Dictionary<string, byte[]> { ["../../evil.dll"] = [1] })
        };
        var catalog = Catalog();

        var refused = await Assert.ThrowsAsync<InvalidDataException>(async () =>
        {
            using var file = await catalog.OpenAsync(content, Token);
            await catalog.InstallAsync(file, Token);
        });

        Assert.Contains(said, refused.Message, StringComparison.Ordinal);
        Assert.Empty(catalog.Pending);
        Assert.Empty(Directory.GetFileSystemEntries(Path.Combine(Plugins, ".pending")));
        Assert.Empty(Directory.GetFiles(_temp, "evil.dll", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task One_installed_from_a_file_is_left_to_the_user_by_updates_and_by_what_comes_with_naqel()
    {
        PluginPackages.Write(Bundled, "My.Plugin", "2.0.0");
        PluginPackages.Write(Feed, "My.Plugin", "3.0.0");
        var catalog = new PluginCatalog(Plugins, [Feed], Bundled);
        using (var file = await catalog.OpenAsync(PluginPackages.Zip("My.Plugin"), Token))
        {
            await catalog.InstallAsync(file, Token);
        }
        PluginCatalog.ApplyPending(Plugins);

        await catalog.InstallBundledAsync(Bundled, new Dictionary<string, string>(), Token);

        Assert.Null(await catalog.FindUpdateAsync("My.Plugin", "1.0.0", Token));
        Assert.Empty(catalog.Pending);
        Assert.Equal("1.0.0", Assert.Single(catalog.Installed).Version);
        // Chosen in the catalog, it's replaced
        await catalog.InstallAsync("My.Plugin", "3.0.0", Feed, Token);
        Assert.Equal([new PendingPluginChange("My.Plugin", "3.0.0")], catalog.Pending);
    }

    [Fact]
    public async Task A_source_that_cant_be_reached_keeps_nothing_from_the_others()
    {
        PluginPackages.Write(Feed, "Acme.Greeting", "1.0.0");
        // Nothing listens on port 1, which NuGet tries again and again
        var gone = "https://127.0.0.1:1/index.json";
        var catalog = new PluginCatalog(Plugins, [gone, Feed]) { Patience = TimeSpan.FromSeconds(3) };

        var search = await catalog.SearchAsync(cancellationToken: Token);
        await catalog.InstallAsync("Acme.Greeting", cancellationToken: Token);
        var update = await catalog.FindUpdateAsync("Acme.Greeting", "0.9.0", Token);

        Assert.Equal(["Acme.Greeting"], search.Entries.Select(entry => entry.Id));
        Assert.Equal([gone], search.Unreachable);
        Assert.Equal("1.0.0", update?.Version);
        Assert.Single(catalog.Pending);
        // With no other, why it can't be reached is said, rather than that there's nothing
        var alone = new PluginCatalog(Plugins, [gone]) { Patience = TimeSpan.FromSeconds(0.3) };
        await Assert.ThrowsAnyAsync<Exception>(() => alone.SearchAsync(cancellationToken: Token));
        await Assert.ThrowsAnyAsync<Exception>(() => alone.FindUpdateAsync("Acme.Greeting", null, Token));
        Assert.IsNotType<KeyNotFoundException>(await Assert.ThrowsAnyAsync<Exception>(() => alone.InstallAsync("Acme.Greeting", cancellationToken: Token)));
    }

    [Fact]
    public async Task Without_a_version_the_newest_built_for_this_naqel_is_installed()
    {
        PluginPackages.Write(Feed, "Acme.Greeting", "1.0.0");
        PluginPackages.Write(Feed, "Acme.Greeting", "1.1.0");
        PluginPackages.Write(Feed, "Acme.Greeting", "2.0.0", abstractions: PluginPackages.NextMajor);

        var (manifest, _) = await Catalog().InstallAsync("Acme.Greeting", cancellationToken: Token);

        Assert.Equal("1.1.0", manifest.Version);
    }
}
