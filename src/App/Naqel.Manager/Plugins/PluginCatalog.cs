using System.Runtime.ExceptionServices;
using System.Text.Json;
using Naqel.Plugins;
using NuGet.Common;
using NuGet.Packaging;
using NuGet.Packaging.Core;
using NuGet.Protocol;
using NuGet.Protocol.Core.Types;
using NuGet.Versioning;

namespace Naqel.Manager;

/// <summary>
/// Finds plugins in NuGet sources, such as nuget.org or a folder of packages, and installs, updates and removes them.
/// A change is staged first, then carried out with <see cref="ApplyPending(string, string)"/> once the plugin is
/// unloaded, or when Naqel starts next if its files are still in use.
/// </summary>
/// <remarks>
/// A plugin's package:
/// <list type="bullet">
/// <item>has the package type <see cref="PackageType"/>, by which the catalog asks a source for plugins alone, whatever
/// they're called;</item>
/// <item>has the tags <see cref="PackageTag"/> and <see cref="ApiTagPrefix"/> followed by the version of
/// <c>Naqel.Plugins</c> it's built against, so a search can tell which fit (<see cref="PluginContract.Supports(string)"/>)
/// without downloading them. That's a tag rather than a dependency, as a plugin package has none: the catalog installs
/// it alone. One in a category (<see cref="PluginCategories"/>) has the tag <see cref="CategoryTagPrefix"/> followed by
/// it too;</item>
/// <item>has its <see cref="PluginManifest.FileName"/> at the package's root, whose id is the package's id;</item>
/// <item>has its assemblies in a <c>plugin/</c> folder: its own, and those of every library it uses, since the catalog
/// installs one package, not its dependencies. Naqel brings <c>Naqel.Plugins</c> itself.</item>
/// </list>
/// </remarks>
public sealed class PluginCatalog
{
    /// <summary>
    /// The NuGet package type every plugin package has.
    /// </summary>
    public const string PackageType = "NaqelPlugin";

    /// <summary>
    /// The tag every plugin package has.
    /// </summary>
    public const string PackageTag = "naqel-plugin";

    /// <summary>
    /// The start of the tag that says which version of <c>Naqel.Plugins</c> a plugin package is built against,
    /// such as <c>naqel-api-1.0.0</c>.
    /// </summary>
    public const string ApiTagPrefix = "naqel-api-";

    /// <summary>
    /// The start of the tag that says which category a plugin package is in, such as <c>naqel-category-storage</c>.
    /// </summary>
    public const string CategoryTagPrefix = "naqel-category-";

    /// <summary>
    /// The start of each tag that says what a plugin can use of the user's, such as <c>naqel-uses-website-accounts</c>.
    /// </summary>
    public const string UsesTagPrefix = "naqel-uses-";

    private const string PendingFolder = ".pending";
    private const string TrashFolder = ".trash";
    private const string RemovalSuffix = ".remove";
    private const string StagingSuffix = ".staging";
    private const string PluginFolder = "plugin/";
    private static readonly JsonSerializerOptions ManifestJson = new() { PropertyNameCaseInsensitive = true };

    // Naqel's account on nuget.org, which alone makes a plugin one of Naqel's own
    private const string OwnAccount = "Proless";

    private readonly string _plugins;

    /// <summary>
    /// A catalog over <paramref name="sources"/>, such as <c>https://api.nuget.org/v3/index.json</c> or a folder, installing
    /// into <paramref name="pluginsDirectory"/>.
    /// </summary>
    /// <param name="pluginsDirectory">Where plugins are installed</param>
    /// <param name="sources">Where plugins come from, in order</param>
    /// <param name="included">A folder with packages of Naqel's own plugins that came with the app, the last source, or
    /// <c>null</c> for none</param>
    public PluginCatalog(string pluginsDirectory, IEnumerable<string> sources, string? included = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(pluginsDirectory);
        ArgumentNullException.ThrowIfNull(sources);
        _plugins = Path.GetFullPath(pluginsDirectory);
        Included = included;
        Sources = included == null ? [.. sources] : [.. sources, included];
    }

    // Who owns a package is known only where the source itself says it, not the package, as anyone can write one
    internal Func<string, bool> IsNuGetOrg { get; init; } = source => Uri.TryCreate(source, UriKind.Absolute, out var address) && address is { Scheme: "https", Host: "api.nuget.org" };

    // A folder, which stands in for a feed that signs in the tests, has no certificates to name
    internal Func<string, CancellationToken, Task<IReadOnlySet<string>?>> CertificatesOf { get; init; } = PackageSignature.CertificatesOfAsync;

    /// <summary>
    /// Whether <paramref name="id"/> can be a plugin's: a package's id, such as <c>Naqel.Plugin.Http</c>. A plugin's folders
    /// are named by its id, so nothing else is taken for one, neither a path nor Naqel's own folders beside the plugins'.
    /// </summary>
    internal static bool IsId(string id) => PackageIdValidator.IsValidPackageId(id);

    /// <summary>
    /// Where plugins come from, in order.
    /// </summary>
    public IReadOnlyList<string> Sources { get; }

    /// <summary>
    /// The folder with the plugins that came with the app, among the <see cref="Sources"/>, or <c>null</c>.
    /// </summary>
    public string? Included { get; }

    /// <summary>
    /// The installed plugins, as their manifests describe them.
    /// </summary>
    public IReadOnlyList<PluginManifest> Installed
    {
        get
        {
            if (!Directory.Exists(_plugins))
            {
                return [];
            }
            var manifests = new List<PluginManifest>();
            foreach (var directory in Directory.GetDirectories(_plugins).Where(path => !Path.GetFileName(path).StartsWith('.')).Order(StringComparer.Ordinal))
            {
                try
                {
                    manifests.Add(PluginHost.ReadManifest(directory));
                }
                catch (InvalidDataException)
                {
                    // The plugin host explains it when it loads
                }
            }
            return manifests;
        }
    }

    /// <summary>
    /// Where a plugin that's installed, or about to be, is from, or <c>null</c> where nothing says, such as for a folder
    /// copied there by hand.
    /// </summary>
    public PluginOrigin? OriginOf(string id)
    {
        if (!IsId(id))
        {
            return null;
        }
        var pending = Path.Combine(_plugins, PendingFolder, id);
        return PluginOrigin.Read(Directory.Exists(pending) ? pending : Path.Combine(_plugins, id));
    }

    /// <summary>
    /// The changes that take effect when Naqel starts next.
    /// </summary>
    public IReadOnlyList<PendingPluginChange> Pending
    {
        get
        {
            var pending = Path.Combine(_plugins, PendingFolder);
            if (!Directory.Exists(pending))
            {
                return [];
            }
            // One still being staged isn't pending yet
            var installs = Directory.GetDirectories(pending).Where(directory => !IsStaging(directory)).Select(directory => new PendingPluginChange(Path.GetFileName(directory), PluginHost.ReadManifest(directory).Version));
            var removals = Directory.GetFiles(pending, "*" + RemovalSuffix).Select(file => new PendingPluginChange(Path.GetFileName(file)[..^RemovalSuffix.Length], null));
            return [.. installs.Concat(removals).OrderBy(change => change.Id, StringComparer.Ordinal)];
        }
    }

    // How long a source may take to answer, as NuGet tries one that can't be reached again for much longer
    internal TimeSpan Patience { get; init; } = TimeSpan.FromSeconds(10);

    // What a source answers, if it does in time; a package itself may take longer to download
    private async Task<T> InTimeAsync<T>(string source, Func<CancellationToken, Task<T>> ask, CancellationToken cancellationToken)
    {
        using var patience = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        patience.CancelAfter(Patience);
        try
        {
            return await ask(patience.Token).WaitAsync(patience.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException($"{LinkPasswords.Without(source)} didn't answer within {Patience.TotalSeconds:0} seconds");
        }
    }

    // Why a source failed, without the password in its address, which NuGet writes out
    private static Exception WithoutPassword(Exception problem, string source) =>
        Uri.TryCreate(source, UriKind.Absolute, out var address) && LinkPasswords.HideIn(problem.Message, address) is var message && message != problem.Message ? new FatalProtocolException(message) : problem;

    /// <summary>
    /// The plugins the sources offer that match <paramref name="query"/>, newest version each, the first source's when
    /// several have one; and the sources that couldn't be reached, which the others don't wait for or fail with.
    /// </summary>
    /// <exception cref="Exception">No source could be reached, and why the first couldn't</exception>
    public async Task<CatalogSearch> SearchAsync(string query = "", CancellationToken cancellationToken = default)
    {
        var searches = Sources.Select(async source =>
        {
            try
            {
                return (Source: source, Found: await InTimeAsync(source, token => SearchAsync(source, query, token), cancellationToken).ConfigureAwait(false), Problem: (Exception?)null);
            }
#pragma warning disable CA1031 // A source can fail in any way; the others are searched all the same
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
#pragma warning restore CA1031
            {
                return (Source: source, Found: [], Problem: WithoutPassword(ex, source));
            }
        });
        var results = await Task.WhenAll(searches).ConfigureAwait(false);
        ThrowIfAllFailed([.. results.Select(result => result.Problem).OfType<Exception>()]);
        return new CatalogSearch(
            [.. results.SelectMany(result => result.Found).DistinctBy(entry => entry.Id, StringComparer.OrdinalIgnoreCase)],
            [.. results.Where(result => result.Problem != null).Select(result => LinkPasswords.Without(result.Source))]);
    }

    private async Task<List<CatalogEntry>> SearchAsync(string source, string query, CancellationToken cancellationToken)
    {
        var entries = new List<CatalogEntry>();
        var search = await Repository.Factory.GetCoreV3(source).GetResourceAsync<PackageSearchResource>(cancellationToken).ConfigureAwait(false);
        if (search == null)
        {
            // A source that can't search, such as some private feeds, still installs by id
            return entries;
        }
        // Asked for plugins alone, whatever they're called. A folder is read whole, and a feed that doesn't know package types
        // is asked for their tag, as they could be anywhere among its other packages
        var isFolder = Uri.TryCreate(source, UriKind.Absolute, out var address) && address.IsFile;
        var knowsTypes = search.SupportsPackageTypeFiltering;
        var filter = new SearchFilter(includePrerelease: true) { PackageType = knowsTypes ? PackageType : null };
        var words = knowsTypes || isFolder ? query : $"{PackageTag} {query}".TrimEnd();
        var results = await search.SearchAsync(words, filter, 0, isFolder ? int.MaxValue : 100, NullLogger.Instance, cancellationToken).ConfigureAwait(false);
        // A folder lists every version of each, in the disk's order, where a feed lists only the newest
        foreach (var package in results.GroupBy(found => found.Identity.Id, StringComparer.OrdinalIgnoreCase).Select(versions => versions.MaxBy(found => found.Identity.Version)!))
        {
            if (!IsPlugin(package))
            {
                continue;
            }
            var owner = OwnerOf(package, source);
            // The newest version is built for newer contracts than Naqel's: an older one may still fit
            var fitting = Fits(package) ? package : await NewestFittingAsync(source, package.Identity.Id, cancellationToken).ConfigureAwait(false) ?? package;
            entries.Add(EntryOf(fitting, source, owner));
        }
        return entries;
    }

    private static bool IsPlugin(IPackageSearchMetadata package) => TagsOf(package.Tags).Contains(PackageTag, StringComparer.OrdinalIgnoreCase);

    // Without any source, or with one that answered, there's something to say
    private void ThrowIfAllFailed(List<Exception> problems)
    {
        if (problems.Count > 0 && problems.Count == Sources.Count)
        {
            ExceptionDispatchInfo.Throw(problems[0]);
        }
    }

    /// <summary>
    /// An update for an installed plugin: its newest version built for this Naqel, from the first source that has one from who
    /// the installed one is from, if that's newer than <paramref name="current"/>; otherwise <c>null</c>. A source that can't be
    /// reached has none, and one installed from a file has none anywhere: another's plugin can have the same id.
    /// </summary>
    /// <param name="id">The plugin's package id</param>
    /// <param name="current">The version installed, or <c>null</c> when it isn't known</param>
    /// <param name="cancellationToken">Stops looking</param>
    /// <exception cref="Exception">No source could be reached, and why the first couldn't</exception>
    public async Task<CatalogEntry?> FindUpdateAsync(string id, string? current, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(id);
        if (OriginOf(id) is not { Local: false } origin)
        {
            return null;
        }
        var problems = new List<Exception>();
        foreach (var source in Sources)
        {
            try
            {
                var newest = await InTimeAsync(source, token => NewestFittingAsync(source, id, token), cancellationToken).ConfigureAwait(false);
                if (newest == null)
                {
                    continue;
                }
                var owner = await InTimeAsync(source, token => FindOwnerAsync(source, id, token), cancellationToken).ConfigureAwait(false);
                if (!origin.IsSameAs(From(source, owner)))
                {
                    continue;
                }
                return NuGetVersion.TryParse(current, out var installed) && newest.Identity.Version <= installed ? null : EntryOf(newest, source, owner);
            }
#pragma warning disable CA1031 // A source can fail in any way; the others are asked all the same
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
#pragma warning restore CA1031
            {
                problems.Add(WithoutPassword(ex, source));
            }
        }
        ThrowIfAllFailed(problems);
        return null;
    }

    // Those that came with the app are Naqel's own as much as the app is, so nuget.org has their updates
    private PluginOrigin From(string source, PackageOwner owner) => source == Included ? new()
    {
        Official = true,
        Publishers = CatalogEntry.PublishersOf(source, fromNuGetOrg: true, [OwnAccount])
    } : new()
    {
        Official = owner.Accounts.Contains(OwnAccount, StringComparer.OrdinalIgnoreCase),
        Publishers = CatalogEntry.PublishersOf(source, IsNuGetOrg(source), owner.Accounts)
    };

    // Only nuget.org's search says who owns a package, not what it has about its versions
    private async Task<PackageOwner> FindOwnerAsync(string source, string id, CancellationToken cancellationToken)
    {
        if (!IsNuGetOrg(source))
        {
            return PackageOwner.Unknown;
        }
        var search = await Repository.Factory.GetCoreV3(source).GetResourceAsync<PackageSearchResource>(cancellationToken).ConfigureAwait(false);
        // A folder, which stands in for nuget.org in the tests, doesn't know its search's words
        var query = Uri.TryCreate(source, UriKind.Absolute, out var address) && !address.IsFile ? "packageid:" + id : id;
        var found = search == null ? [] : await search.SearchAsync(query, new SearchFilter(includePrerelease: true), 0, 20, NullLogger.Instance, cancellationToken).ConfigureAwait(false);
        return found.FirstOrDefault(package => package.Identity.Id.Equals(id, StringComparison.OrdinalIgnoreCase)) is { } package ? OwnerOf(package, source) : PackageOwner.Unknown;
    }

    private PackageOwner OwnerOf(IPackageSearchMetadata package, string source) => IsNuGetOrg(source)
        ? new PackageOwner([.. (package.Owners ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)], package.PrefixReserved)
        : PackageOwner.Unknown;

    private sealed record PackageOwner(IReadOnlyList<string> Accounts, bool Verified)
    {
        public static PackageOwner Unknown { get; } = new([], false);
    }

    /// <summary>
    /// The version of <c>Naqel.Plugins</c> a package's tags say it's built against, or <c>null</c>.
    /// </summary>
    public static string? ApiVersionOf(string? tags) => AfterPrefix(tags, ApiTagPrefix);

    /// <summary>
    /// The category a package's tags say it's in, or <c>null</c>; it may be one this Naqel doesn't know.
    /// </summary>
    public static string? CategoryOf(string? tags) => AfterPrefix(tags, CategoryTagPrefix);

    /// <summary>
    /// What a package's tags say the plugin can use of the user's.
    /// </summary>
    public static IReadOnlyList<string> UsesOf(string? tags) => [.. AllAfterPrefix(tags, UsesTagPrefix)];

    // What follows a prefix in the first tag that starts with it
    private static string? AfterPrefix(string? tags, string prefix) => AllAfterPrefix(tags, prefix).FirstOrDefault();

    private static IEnumerable<string> AllAfterPrefix(string? tags, string prefix) =>
        TagsOf(tags).Where(tag => tag.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && tag.Length > prefix.Length).Select(tag => tag[prefix.Length..]);

    private static string[] TagsOf(string? tags) => (tags ?? "").Split([' ', ',', ';'], StringSplitOptions.RemoveEmptyEntries);

    private static bool Fits(IPackageSearchMetadata package) => PluginContract.Supports(ApiVersionOf(package.Tags));

    private CatalogEntry EntryOf(IPackageSearchMetadata package, string source, PackageOwner owner) =>
        new(package.Identity.Id, package.Identity.Version.ToNormalizedString(), package.Title is { Length: > 0 } title ? title : package.Identity.Id,
            package.Description, package.Authors, CategoryOf(package.Tags), LinkPasswords.Without(source), Fits(package))
        {
            Uses = UsesOf(package.Tags),
            Owners = owner.Accounts,
            Verified = owner.Verified,
            Origin = From(source, owner),
            HomePage = OnTheWeb(package.ProjectUrl),
            License = package.LicenseMetadata is { Type: LicenseType.Expression } license ? license.License : null,
            LicensePage = OnTheWeb(package.LicenseUrl)
        };

    // Whoever made the package wrote its addresses, and the UIs open them
    private static Uri? OnTheWeb(Uri? address) => address is { IsAbsoluteUri: true, Scheme: "https" or "http" } ? address : null;

    // The newest version of a plugin in a source that this Naqel's contracts support
    private static async Task<IPackageSearchMetadata?> NewestFittingAsync(string source, string id, CancellationToken cancellationToken)
    {
        var metadata = await Repository.Factory.GetCoreV3(source).GetResourceAsync<PackageMetadataResource>(cancellationToken).ConfigureAwait(false);
        if (metadata == null)
        {
            return null;
        }
        using var cache = new SourceCacheContext();
        var packages = await metadata.GetMetadataAsync(id, includePrerelease: true, includeUnlisted: false, cache, NullLogger.Instance, cancellationToken).ConfigureAwait(false);
        return packages.Where(Fits).MaxBy(package => package.Identity.Version);
    }

    /// <summary>
    /// Installs a plugin, or updates it to another version: staged, and carried out by
    /// <see cref="ApplyPending(string, string)"/> once the plugin is unloaded, or when Naqel starts next.
    /// </summary>
    /// <param name="id">The plugin's package id</param>
    /// <param name="version">The version, or <c>null</c> for the newest built for this Naqel</param>
    /// <param name="source">The source to take it from, or <c>null</c> for the first that has it, from who the one installed is
    /// from if there is one</param>
    /// <param name="cancellationToken">Stops installing</param>
    /// <returns>The plugin's manifest, and who it's from</returns>
    /// <exception cref="KeyNotFoundException">No source has the package, or that version of it</exception>
    /// <exception cref="InvalidDataException">The package isn't a plugin</exception>
    /// <exception cref="PluginProblemException">It's a plugin this Naqel can't load, and why</exception>
    public async Task<InstalledPackage> InstallAsync(string id, string? version = null, string? source = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(id);
        if (!IsId(id))
        {
            throw new KeyNotFoundException($"{id} isn't a plugin's id");
        }
        using var cache = new SourceCacheContext { NoCache = true };
        using var package = new MemoryStream();
        var origin = await DownloadAsync(id, version, source, package, cache, cancellationToken).ConfigureAwait(false);
        package.Position = 0;

        using var reader = new PackageArchiveReader(package);
        // The package's version is the plugin's, whatever its manifest says, so what's installed compares with the catalog
        var manifest = ReadManifest(reader, id) with { Version = reader.NuspecReader.GetVersion().ToNormalizedString() };
        // What the user was told before they chose it is what its tags say
        if (manifest.Uses.Except(UsesOf(reader.NuspecReader.GetTags()), StringComparer.OrdinalIgnoreCase).FirstOrDefault() is { } hidden)
        {
            throw new InvalidDataException($"The package {id} uses {hidden}, but doesn't say so with the tag {UsesTagPrefix}{hidden}");
        }
        var files = reader.GetFiles().Where(file => file.StartsWith(PluginFolder, StringComparison.OrdinalIgnoreCase) && !file.EndsWith('/')).ToList();
        if (files.Count == 0)
        {
            throw new InvalidDataException($"The package {id} has nothing in {PluginFolder}");
        }
        if (!files.Any(file => file.Equals(PluginFolder + manifest.Assembly, StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidDataException($"The package {id} doesn't have its assembly {manifest.Assembly} in {PluginFolder}");
        }

        await StageAsync(manifest, files.Select(file => (file[PluginFolder.Length..], (Func<Stream>)(() => reader.GetStream(file)))), origin, cancellationToken).ConfigureAwait(false);
        return new InstalledPackage(manifest, origin.Publishers);
    }

    /// <summary>
    /// Reads a plugin the user has as a file, to install it with <see cref="InstallAsync(PluginFile, CancellationToken)"/>.
    /// </summary>
    /// <exception cref="InvalidDataException">It isn't a plugin, and why, as the end of a sentence</exception>
    /// <exception cref="PluginProblemException">It's a plugin this Naqel can't load, and why</exception>
    public Task<PluginFile> OpenAsync(Stream content, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        return PluginFile.OpenAsync(content, Path.Combine(_plugins, PendingFolder), cancellationToken);
    }

    /// <summary>
    /// Installs a plugin the user has as a file, in place of one of the same id, whoever that's from: staged, as one from a
    /// source is.
    /// </summary>
    /// <exception cref="PluginProblemException">It's a plugin this Naqel can't load, and why</exception>
    public Task InstallAsync(PluginFile file, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(file);
        return StageAsync(file.Manifest, file.Files, new PluginOrigin { Local = true }, cancellationToken);
    }

    // Staged whole, then moved into place once the plugin is unloaded, or on the next start; a half-written folder never loads
    private async Task StageAsync(PluginManifest manifest, IEnumerable<(string Path, Func<Stream> Open)> files, PluginOrigin origin, CancellationToken cancellationToken)
    {
        var pending = Path.Combine(_plugins, PendingFolder);
        var staging = Path.Combine(pending, manifest.Id + StagingSuffix);
        var target = Path.Combine(pending, manifest.Id);
        try
        {
            DeleteDirectory(staging);
            Directory.CreateDirectory(staging);
            foreach (var (path, open) in files)
            {
                var destination = Path.GetFullPath(Path.Combine(staging, path));
                if (!destination.StartsWith(staging + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException($"{manifest.Id} has a file outside its plugin folder: {path}");
                }
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                using var input = open();
                using var output = File.Create(destination);
                await input.CopyToAsync(output, cancellationToken).ConfigureAwait(false);
            }
            await File.WriteAllTextAsync(Path.Combine(staging, PluginManifest.FileName), JsonSerializer.Serialize(manifest), cancellationToken).ConfigureAwait(false);
            await origin.WriteAsync(staging, cancellationToken).ConfigureAwait(false);
            // Before it takes the place of one that works
            PluginFit.Check(manifest, staging);
            DeleteDirectory(target);
            File.Delete(Path.Combine(pending, manifest.Id + RemovalSuffix));
            Directory.Move(staging, target);
        }
        catch
        {
            TryDeleteDirectory(staging);
            throw;
        }
    }

    /// <summary>
    /// Installs the plugins named, such as in a server's configuration, as Naqel starts: the newest version of each built for
    /// this Naqel, where it isn't installed, or can't load as it's installed. One installed this way before and then removed
    /// stays removed. The changes are staged, to be carried out before the plugins load; one that can't be installed keeps
    /// none of the others from it, nor waits longer than a minute.
    /// </summary>
    /// <param name="ids">The plugins' package ids</param>
    /// <param name="before">Those that were installed already when this was last done</param>
    /// <param name="cancellationToken">Stops installing</param>
    public async Task<NamedPlugins> InstallNamedAsync(IReadOnlyList<string> ids, IReadOnlySet<string> before, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(ids);
        ArgumentNullException.ThrowIfNull(before);
        var loadable = Installed.Where(manifest => PluginContract.Supports(manifest.ApiVersion)).Select(manifest => manifest.Id)
            .Concat(Pending.Where(change => !change.IsRemoval).Select(change => change.Id)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        // By name whatever its case, as an id is, also where folders' names aren't
        var there = (Directory.Exists(_plugins) ? Directory.EnumerateDirectories(_plugins).Select(folder => Path.GetFileName(folder)) : []).ToHashSet(StringComparer.OrdinalIgnoreCase);
        using var patience = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        patience.CancelAfter(TimeSpan.FromMinutes(1));
        var results = await Task.WhenAll(ids.Distinct(StringComparer.OrdinalIgnoreCase).Select(async id =>
        {
            var removed = before.Contains(id, StringComparer.OrdinalIgnoreCase) && !there.Contains(id);
            if (loadable.Contains(id) || removed)
            {
                return (Id: id, Installed: (InstalledPackage?)null, Problem: (Exception?)null);
            }
            try
            {
                return (id, await InstallAsync(id, cancellationToken: patience.Token).ConfigureAwait(false), null);
            }
#pragma warning disable CA1031 // One can fail in any way; Naqel starts without it, and tries again on its next start
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
#pragma warning restore CA1031
            {
                return (id, null, ex);
            }
        })).ConfigureAwait(false);
        return new NamedPlugins(
            [.. results.Where(result => result.Problem == null).Select(result => result.Id)],
            [.. results.Select(result => result.Installed).OfType<InstalledPackage>()],
            results.Where(result => result.Problem != null).ToDictionary(result => result.Id, result => result.Problem!, StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Installs the plugins that came with the app (<see cref="Included"/>), as Naqel starts: each that isn't installed, and in
    /// place of Naqel's own that are older or can't load, so they're updated with the app. One installed this way before and
    /// then removed stays removed, and one of the same id from elsewhere stays as it is. The changes are staged, as with
    /// <see cref="InstallNamedAsync"/>.
    /// </summary>
    /// <param name="before">Those that were installed already when this was last done</param>
    /// <param name="cancellationToken">Stops installing</param>
    public async Task<NamedPlugins> InstallIncludedAsync(IReadOnlySet<string> before, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(before);
        var (done, added, problems) = (new List<string>(), new List<InstalledPackage>(), new Dictionary<string, Exception>(StringComparer.OrdinalIgnoreCase));
        var installed = Installed.ToDictionary(manifest => manifest.Id, StringComparer.OrdinalIgnoreCase);
        var pending = Pending.Select(change => change.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        string[] files = Included == null ? [] : Directory.GetFiles(Included, "*.nupkg");
        foreach (var file in files.Order(StringComparer.Ordinal))
        {
            var id = Path.GetFileName(file);
            try
            {
                PackageIdentity package;
                using (var reader = new PackageArchiveReader(file))
                {
                    package = reader.GetIdentity();
                }
                id = package.Id;
                var there = Directory.Exists(Path.Combine(_plugins, id));
                var wanted = there ? IsOlder(package) : !before.Contains(id, StringComparer.OrdinalIgnoreCase);
                if (wanted && !pending.Contains(id))
                {
                    added.Add(await InstallAsync(id, package.Version.ToNormalizedString(), Included, cancellationToken).ConfigureAwait(false));
                }
                done.Add(id);
            }
#pragma warning disable CA1031 // One can fail in any way; Naqel starts without it, and tries again on its next start
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
#pragma warning restore CA1031
            {
                problems[id] = ex;
            }
        }
        return new NamedPlugins(done, added, problems);

        // Whether the one installed is Naqel's own, and older or not for this Naqel; one without a manifest can't be anything
        bool IsOlder(PackageIdentity package) => !installed.TryGetValue(package.Id, out var manifest)
            || OriginOf(manifest.Id) is { Official: true }
            && (!PluginContract.Supports(manifest.ApiVersion) || !NuGetVersion.TryParse(manifest.Version, out var version) || version < package.Version);
    }

    /// <summary>
    /// Removes a plugin: staged, and carried out by <see cref="ApplyPending(string, string)"/> once the plugin is
    /// unloaded, or when Naqel starts next. Its data folder stays. A pending install of it is dropped.
    /// </summary>
    /// <exception cref="KeyNotFoundException">There's no such plugin installed or about to be</exception>
    public void Remove(string id)
    {
        ArgumentException.ThrowIfNullOrEmpty(id);
        var pending = Path.Combine(_plugins, PendingFolder);
        var installed = IsId(id) && Directory.Exists(Path.Combine(_plugins, id));
        var staged = IsId(id) && Directory.Exists(Path.Combine(pending, id));
        if (!installed && !staged)
        {
            throw new KeyNotFoundException($"The plugin {id} isn't installed");
        }
        DeleteDirectory(Path.Combine(pending, id));
        if (installed)
        {
            Directory.CreateDirectory(pending);
            File.WriteAllText(Path.Combine(pending, id + RemovalSuffix), "");
        }
    }

    /// <summary>
    /// Carries out the pending changes in <paramref name="pluginsDirectory"/>: before any plugin loads, which
    /// <see cref="PluginHost.LoadAsync(CancellationToken)"/> does by itself.
    /// </summary>
    /// <remarks>
    /// A plugin's old folder is moved aside before anything else, so a change either happens whole or not at all: one
    /// whose old folder is in use, such as by another running Naqel, stays pending for the next start, and Naqel starts
    /// with the plugin as it was. What was moved aside is deleted when it's no longer in use.
    /// </remarks>
    /// <returns>The changes that stayed pending</returns>
    public static IReadOnlyList<string> ApplyPending(string pluginsDirectory)
    {
        var trash = Path.Combine(pluginsDirectory, TrashFolder);
        EmptyTrash(trash);
        var pending = Path.Combine(pluginsDirectory, PendingFolder);
        if (!Directory.Exists(pending))
        {
            return [];
        }

        foreach (var file in Directory.GetFiles(pending, "*" + PluginFile.Suffix))
        {
            // Naqel was ended while it read it
            TryDeleteFile(file);
        }
        var left = new List<string>();
        foreach (var removal in Directory.GetFiles(pending, "*" + RemovalSuffix))
        {
            var id = Path.GetFileName(removal)[..^RemovalSuffix.Length];
            if (!IsId(id) || MoveAside(Path.Combine(pluginsDirectory, id), trash))
            {
                TryDeleteFile(removal);
            }
            else
            {
                left.Add(id);
            }
        }
        foreach (var install in Directory.GetDirectories(pending))
        {
            if (IsStaging(install))
            {
                // Naqel was stopped while it staged it
                TryDeleteDirectory(install);
                continue;
            }
            var id = Path.GetFileName(install);
            if (!MoveAside(Path.Combine(pluginsDirectory, id), trash) || !TryMove(install, Path.Combine(pluginsDirectory, id)))
            {
                left.Add(id);
            }
        }
        EmptyTrash(trash);
        return left;
    }

    private static bool IsStaging(string directory) => directory.EndsWith(StagingSuffix, StringComparison.Ordinal);

    private static void TryDeleteFile(string file)
    {
        try
        {
            File.Delete(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    // What stays behind is in nothing's way, and tried again on the next start
    private static void TryDeleteDirectory(string directory)
    {
        try
        {
            DeleteDirectory(directory);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>
    /// Carries out the pending change of one plugin, which isn't loaded: moves its new version in, or its folder out.
    /// </summary>
    /// <returns>Whether it's done; <c>false</c> when the plugin's old folder is still in use, so the change stays pending
    /// for the next start, or there was no change</returns>
    public static bool ApplyPending(string pluginsDirectory, string id)
    {
        ArgumentException.ThrowIfNullOrEmpty(pluginsDirectory);
        ArgumentException.ThrowIfNullOrEmpty(id);
        if (!IsId(id))
        {
            return false;
        }
        var trash = Path.Combine(pluginsDirectory, TrashFolder);
        var pending = Path.Combine(pluginsDirectory, PendingFolder);
        var removal = Path.Combine(pending, id + RemovalSuffix);
        var install = Path.Combine(pending, id);
        bool done;
        if (File.Exists(removal))
        {
            done = MoveAside(Path.Combine(pluginsDirectory, id), trash);
            if (done)
            {
                File.Delete(removal);
            }
        }
        else if (Directory.Exists(install))
        {
            done = MoveAside(Path.Combine(pluginsDirectory, id), trash) && TryMove(install, Path.Combine(pluginsDirectory, id));
        }
        else
        {
            return false;
        }
        EmptyTrash(trash);
        return done;
    }

    // Moving a folder fails while a file in it is in use, before anything in it changed
    private static bool MoveAside(string directory, string trash)
    {
        if (!Directory.Exists(directory))
        {
            return true;
        }
        try
        {
            Directory.CreateDirectory(trash);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
        return TryMove(directory, Path.Combine(trash, Path.GetFileName(directory) + "-" + Guid.NewGuid().ToString("N")));
    }

    private static bool TryMove(string directory, string to)
    {
        try
        {
            Directory.Move(directory, to);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static void EmptyTrash(string trash)
    {
        if (!Directory.Exists(trash))
        {
            return;
        }
        foreach (var directory in Directory.GetDirectories(trash))
        {
            try
            {
                Directory.Delete(directory, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Still in use; deleted on a later start
            }
        }
    }

    // The package from the source given, or else the first that has it from who the one installed is from, and where it's from
    private async Task<PluginOrigin> DownloadAsync(string id, string? version, string? from, Stream destination, SourceCacheContext cache, CancellationToken cancellationToken)
    {
        var wanted = version == null ? null : NuGetVersion.Parse(version);
        var installed = from == null ? OriginOf(id) : null;
        List<string> sources = from == null ? [.. Sources] : [.. Sources.Where(source => source == from || LinkPasswords.Without(source) == from)];
        Exception? problem = null;
        // Without a version, one for this Naqel is looked for everywhere before any other, which then says why it can't be used
        bool[] fitting = wanted == null ? [true, false] : [false];
        foreach (var onlyFitting in fitting)
        {
            foreach (var source in sources)
            {
                try
                {
                    var (find, chosen, owner) = await InTimeAsync(source, token => ChooseAsync(source, id, wanted, onlyFitting, cache, token), cancellationToken).ConfigureAwait(false);
                    var origin = From(source, owner);
                    if (find == null || chosen == null || installed is { Local: false } && !installed.IsSameAs(origin))
                    {
                        continue;
                    }
                    destination.SetLength(0);
                    if (await find.CopyNupkgToStreamAsync(id, chosen, destination, cache, NullLogger.Instance, cancellationToken).ConfigureAwait(false))
                    {
                        await PackageSignature.CheckAsync(destination, source, id, chosen, await CertificatesOf(source, cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);
                        return origin;
                    }
                }
#pragma warning disable CA1031 // A source can fail in any way; the plugin may be in another
                catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
#pragma warning restore CA1031
                {
                    problem ??= WithoutPassword(ex, source);
                }
            }
        }
        if (problem != null)
        {
            // It may be there
            ExceptionDispatchInfo.Throw(problem);
        }
        throw new KeyNotFoundException(version == null ? $"No source has the plugin {id}" : $"No source has version {version} of the plugin {id}");
    }

    // The version of a plugin to take from a source, if it has one, and who owns it
    private async Task<(FindPackageByIdResource? Find, NuGetVersion? Version, PackageOwner Owner)> ChooseAsync(string source, string id, NuGetVersion? wanted, bool onlyFitting, SourceCacheContext cache, CancellationToken cancellationToken)
    {
        var chosen = onlyFitting ? (await NewestFittingAsync(source, id, cancellationToken).ConfigureAwait(false))?.Identity.Version : wanted;
        var find = await Repository.Factory.GetCoreV3(source).GetResourceAsync<FindPackageByIdResource>(cancellationToken).ConfigureAwait(false);
        if (find == null || onlyFitting && chosen == null)
        {
            return (null, null, PackageOwner.Unknown);
        }
        var versions = (await find.GetAllVersionsAsync(id, cache, NullLogger.Instance, cancellationToken).ConfigureAwait(false)).ToList();
        chosen = chosen == null ? versions.Max() : versions.Find(available => available == chosen);
        return (find, chosen, chosen == null ? PackageOwner.Unknown : await FindOwnerAsync(source, id, cancellationToken).ConfigureAwait(false));
    }

    private static PluginManifest ReadManifest(PackageArchiveReader reader, string id)
    {
        if (!reader.GetFiles().Contains(PluginManifest.FileName, StringComparer.OrdinalIgnoreCase))
        {
            throw new InvalidDataException($"The package {id} has no {PluginManifest.FileName}, so it isn't a Naqel plugin");
        }
        PluginManifest? manifest;
        using (var stream = reader.GetStream(reader.GetFiles().First(file => file.Equals(PluginManifest.FileName, StringComparison.OrdinalIgnoreCase))))
        {
            try
            {
                manifest = JsonSerializer.Deserialize<PluginManifest>(stream, ManifestJson);
            }
            catch (JsonException ex)
            {
                throw new InvalidDataException($"The package {id} has a {PluginManifest.FileName} that isn't valid: {ex.Message}", ex);
            }
        }
        if (manifest == null || !manifest.Id.Equals(id, StringComparison.OrdinalIgnoreCase) || !manifest.Id.Equals(reader.NuspecReader.GetId(), StringComparison.OrdinalIgnoreCase) || manifest.Assembly.Length == 0)
        {
            throw new InvalidDataException($"The package {id} has a {PluginManifest.FileName} with another id, or without an assembly");
        }
        PluginFit.Check(manifest);
        // The package's version is the one installed
        return manifest with { Version = reader.NuspecReader.GetVersion().ToNormalizedString() };
    }

    private static void DeleteDirectory(string path)
    {
        if (Directory.Exists(path))
        {
            Directory.Delete(path, recursive: true);
        }
    }
}
