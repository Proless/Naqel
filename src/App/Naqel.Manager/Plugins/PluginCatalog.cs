using System.Text.Json;
using Naqel.Plugins;
using NuGet.Common;
using NuGet.Packaging;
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
/// <item>has the tags <see cref="PackageTag"/> and <see cref="AbstractionsTagPrefix"/> followed by the version of
/// <c>Naqel.Abstractions</c> it's built against, so a search can tell which fit (<see cref="PluginContract.Supports(string)"/>)
/// without downloading them. That's a tag rather than a dependency, as a plugin package has none: the catalog installs
/// it alone. One in a category (<see cref="PluginCategories"/>) has the tag <see cref="CategoryTagPrefix"/> followed by
/// it too;</item>
/// <item>has its <see cref="PluginManifest.FileName"/> at the package's root, whose id is the package's id;</item>
/// <item>has its assemblies in a <c>plugin/</c> folder: its own, and those of every library it uses, since the catalog
/// installs one package, not its dependencies. Naqel brings <c>Naqel.Abstractions</c> itself.</item>
/// </list>
/// </remarks>
public sealed class PluginCatalog
{
    /// <summary>
    /// The tag every plugin package has.
    /// </summary>
    public const string PackageTag = "naqel-plugin";

    /// <summary>
    /// The start of the tag that says which version of <c>Naqel.Abstractions</c> a plugin package is built against,
    /// such as <c>naqel-abstractions-1.0.0</c>.
    /// </summary>
    public const string AbstractionsTagPrefix = "naqel-abstractions-";

    /// <summary>
    /// The start of the tag that says which category a plugin package is in, such as <c>naqel-category-storage</c>.
    /// </summary>
    public const string CategoryTagPrefix = "naqel-category-";

    private const string PendingFolder = ".pending";
    private const string TrashFolder = ".trash";
    private const string RemovalSuffix = ".remove";
    private const string StagingSuffix = ".staging";
    private const string PluginFolder = "plugin/";
    private static readonly JsonSerializerOptions ManifestJson = new() { PropertyNameCaseInsensitive = true };

    private readonly string _plugins;

    /// <summary>
    /// A catalog over <paramref name="sources"/>, such as <c>https://api.nuget.org/v3/index.json</c> or a folder,
    /// installing into <paramref name="pluginsDirectory"/>.
    /// </summary>
    public PluginCatalog(string pluginsDirectory, IEnumerable<string> sources)
    {
        ArgumentException.ThrowIfNullOrEmpty(pluginsDirectory);
        ArgumentNullException.ThrowIfNull(sources);
        _plugins = Path.GetFullPath(pluginsDirectory);
        Sources = [.. sources];
    }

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

    /// <summary>
    /// The plugins the sources offer that match <paramref name="query"/>, newest version each, the first source's when
    /// several have one.
    /// </summary>
    public async Task<IReadOnlyList<CatalogEntry>> SearchAsync(string query = "", CancellationToken cancellationToken = default)
    {
        var entries = new List<CatalogEntry>();
        foreach (var source in Sources)
        {
            var search = await Repository.Factory.GetCoreV3(source).GetResourceAsync<PackageSearchResource>(cancellationToken).ConfigureAwait(false);
            if (search == null)
            {
                // A source that can't search, such as some private feeds, still installs by id
                continue;
            }
            var results = await search.SearchAsync(query, new SearchFilter(includePrerelease: true), 0, 100, NullLogger.Instance, cancellationToken).ConfigureAwait(false);
            // A folder lists every version of each, in the disk's order, where a feed lists only the newest
            foreach (var package in results.GroupBy(found => found.Identity.Id, StringComparer.OrdinalIgnoreCase).Select(versions => versions.MaxBy(found => found.Identity.Version)!))
            {
                if (!TagsOf(package.Tags).Contains(PackageTag, StringComparer.OrdinalIgnoreCase) || entries.Any(entry => entry.Id.Equals(package.Identity.Id, StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }
                // The newest version is built for newer contracts than Naqel's: an older one may still fit
                var fitting = Fits(package) ? package : await NewestFittingAsync(source, package.Identity.Id, cancellationToken).ConfigureAwait(false) ?? package;
                entries.Add(EntryOf(fitting, source));
            }
        }
        return entries;
    }

    /// <summary>
    /// An update for a plugin: its newest version built for this Naqel, from the first source that has one, if that's
    /// newer than <paramref name="current"/>; otherwise <c>null</c>.
    /// </summary>
    /// <param name="id">The plugin's package id</param>
    /// <param name="current">The version installed, or <c>null</c> when it isn't known</param>
    /// <param name="cancellationToken">Stops looking</param>
    public async Task<CatalogEntry?> FindUpdateAsync(string id, string? current, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(id);
        foreach (var source in Sources)
        {
            var newest = await NewestFittingAsync(source, id, cancellationToken).ConfigureAwait(false);
            if (newest != null)
            {
                if (NuGetVersion.TryParse(current, out var installed) && newest.Identity.Version <= installed)
                {
                    return null;
                }
                return EntryOf(newest, source);
            }
        }
        return null;
    }

    /// <summary>
    /// The version of <c>Naqel.Abstractions</c> a package's tags say it's built against, or <c>null</c>.
    /// </summary>
    public static string? AbstractionsVersionOf(string? tags) => AfterPrefix(tags, AbstractionsTagPrefix);

    /// <summary>
    /// The category a package's tags say it's in, or <c>null</c>; it may be one this Naqel doesn't know.
    /// </summary>
    public static string? CategoryOf(string? tags) => AfterPrefix(tags, CategoryTagPrefix);

    // What follows a prefix in the first tag that starts with it
    private static string? AfterPrefix(string? tags, string prefix) =>
        TagsOf(tags).FirstOrDefault(tag => tag.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && tag.Length > prefix.Length)?[prefix.Length..];

    private static string[] TagsOf(string? tags) => (tags ?? "").Split([' ', ',', ';'], StringSplitOptions.RemoveEmptyEntries);

    private static bool Fits(IPackageSearchMetadata package) => PluginContract.Supports(AbstractionsVersionOf(package.Tags));

    private static CatalogEntry EntryOf(IPackageSearchMetadata package, string source) =>
        new(package.Identity.Id, package.Identity.Version.ToNormalizedString(), package.Title is { Length: > 0 } title ? title : package.Identity.Id,
            package.Description, package.Authors, CategoryOf(package.Tags), source, Fits(package));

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
    /// <param name="version">The version, or <c>null</c> for the newest</param>
    /// <param name="cancellationToken">Stops installing</param>
    /// <returns>The plugin's manifest</returns>
    /// <exception cref="KeyNotFoundException">No source has the package, or that version of it</exception>
    /// <exception cref="InvalidDataException">The package isn't a plugin this Naqel can load</exception>
    public async Task<PluginManifest> InstallAsync(string id, string? version = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(id);
        if (!IsId(id))
        {
            throw new KeyNotFoundException($"{id} isn't a plugin's id");
        }
        using var cache = new SourceCacheContext { NoCache = true };
        using var package = new MemoryStream();
        await DownloadAsync(id, version, package, cache, cancellationToken).ConfigureAwait(false);
        package.Position = 0;

        using var reader = new PackageArchiveReader(package);
        // The package's version is the plugin's, whatever its manifest says, so what's installed compares with the catalog
        var manifest = ReadManifest(reader, id) with { Version = reader.NuspecReader.GetVersion().ToNormalizedString() };
        var files = reader.GetFiles().Where(file => file.StartsWith(PluginFolder, StringComparison.OrdinalIgnoreCase) && !file.EndsWith('/')).ToList();
        if (files.Count == 0)
        {
            throw new InvalidDataException($"The package {id} has nothing in {PluginFolder}");
        }
        if (!files.Any(file => file.Equals(PluginFolder + manifest.Assembly, StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidDataException($"The package {id} doesn't have its assembly {manifest.Assembly} in {PluginFolder}");
        }

        // Staged whole, then moved into place on the next start; a half-written folder never loads
        var pending = Path.Combine(_plugins, PendingFolder);
        var staging = Path.Combine(pending, manifest.Id + StagingSuffix);
        var target = Path.Combine(pending, manifest.Id);
        try
        {
            DeleteDirectory(staging);
            Directory.CreateDirectory(staging);
            foreach (var file in files)
            {
                var destination = Path.GetFullPath(Path.Combine(staging, file[PluginFolder.Length..]));
                if (!destination.StartsWith(staging + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException($"The package {id} has a file outside its plugin folder: {file}");
                }
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                using var input = reader.GetStream(file);
                using var output = File.Create(destination);
                await input.CopyToAsync(output, cancellationToken).ConfigureAwait(false);
            }
            await File.WriteAllTextAsync(Path.Combine(staging, PluginManifest.FileName), JsonSerializer.Serialize(manifest), cancellationToken).ConfigureAwait(false);
            DeleteDirectory(target);
            File.Delete(Path.Combine(pending, manifest.Id + RemovalSuffix));
            Directory.Move(staging, target);
        }
        catch
        {
            TryDeleteDirectory(staging);
            throw;
        }
        return manifest;
    }

    /// <summary>
    /// Installs the plugins that come with Naqel, from a folder of their packages, as it starts: each the
    /// catalog hasn't offered before, a newer version of one installed in an older version, and the version installed
    /// again where its files differ from those Naqel brings now, as a plugin built anew before its version was raised,
    /// such as on a server that follows the code as it changes. One the user removed isn't installed again. The changes
    /// are staged, to be carried out before the plugins load.
    /// </summary>
    /// <param name="folder">The folder of plugin packages that comes with Naqel</param>
    /// <param name="offered">The version of each bundled plugin offered before, by id</param>
    /// <param name="cancellationToken">Stops installing</param>
    /// <returns>The versions offered now, to keep for the next start</returns>
    public async Task<IReadOnlyDictionary<string, string>> InstallBundledAsync(string folder, IReadOnlyDictionary<string, string> offered,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(folder);
        ArgumentNullException.ThrowIfNull(offered);
        var now = new Dictionary<string, string>(offered, StringComparer.OrdinalIgnoreCase);
        if (!Directory.Exists(folder))
        {
            return now;
        }
        var bundled = new PluginCatalog(_plugins, [folder]);
        var installed = Installed.ToDictionary(manifest => manifest.Id, manifest => manifest.Version, StringComparer.OrdinalIgnoreCase);
        // One built for other contracts can't load, whatever its version: the one that comes with Naqel replaces it
        var unloadable = Installed.Where(manifest => !PluginContract.Supports(manifest.AbstractionsVersion))
            .Select(manifest => manifest.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var pending = Pending.Select(change => change.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var change in Pending)
        {
            if (change.IsRemoval)
            {
                installed.Remove(change.Id);
            }
            else if (change.Version != null)
            {
                installed[change.Id] = change.Version;
                unloadable.Remove(change.Id);
            }
        }
        foreach (var entry in await bundled.SearchAsync(cancellationToken: cancellationToken).ConfigureAwait(false))
        {
            if (!entry.Compatible)
            {
                continue;
            }
            var version = NuGetVersion.Parse(entry.Version);
            var isInstalled = installed.TryGetValue(entry.Id, out var current);
            var newer = !isInstalled || !NuGetVersion.TryParse(current, out var installedVersion) || version > installedVersion;
            var install = unloadable.Contains(entry.Id) || (now.TryGetValue(entry.Id, out var before)
                // Offered before: only a newer version, of one that's still installed
                ? NuGetVersion.TryParse(before, out var beforeVersion) && version > beforeVersion && isInstalled && newer
                // Never offered: unless the user installed it, in this version or a newer one
                : newer);
            // The version offered before and installed, built anew: what Naqel brings now is what runs
            install = install || (isInstalled && !pending.Contains(entry.Id) && NuGetVersion.TryParse(current, out var same) && same == version
                && now.TryGetValue(entry.Id, out var offeredBefore) && NuGetVersion.TryParse(offeredBefore, out var offeredVersion) && offeredVersion == version
                && await bundled.DiffersFromInstalledAsync(entry.Id, entry.Version, Path.Combine(_plugins, entry.Id), cancellationToken).ConfigureAwait(false));
            if (install)
            {
                try
                {
                    await bundled.InstallAsync(entry.Id, entry.Version, cancellationToken).ConfigureAwait(false);
                }
                catch (InvalidDataException)
                {
                    // A broken package that comes with Naqel isn't offered; the others are
                    continue;
                }
            }
            now[entry.Id] = entry.Version;
        }
        return now;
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

        var left = new List<string>();
        foreach (var removal in Directory.GetFiles(pending, "*" + RemovalSuffix))
        {
            var id = Path.GetFileName(removal)[..^RemovalSuffix.Length];
            if (!IsId(id) || MoveAside(Path.Combine(pluginsDirectory, id), trash))
            {
                File.Delete(removal);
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
            if (MoveAside(Path.Combine(pluginsDirectory, id), trash))
            {
                Directory.Move(install, Path.Combine(pluginsDirectory, id));
            }
            else
            {
                left.Add(id);
            }
        }
        EmptyTrash(trash);
        return left;
    }

    private static bool IsStaging(string directory) => directory.EndsWith(StagingSuffix, StringComparison.Ordinal);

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
            done = MoveAside(Path.Combine(pluginsDirectory, id), trash);
            if (done)
            {
                Directory.Move(install, Path.Combine(pluginsDirectory, id));
            }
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
            Directory.Move(directory, Path.Combine(trash, Path.GetFileName(directory) + "-" + Guid.NewGuid().ToString("N")));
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

    // Whether a package's plugin files differ from those installed in a folder: a file more or fewer, or other bytes;
    // the manifest, which installing writes anew, doesn't count. A package that can't be read doesn't differ
    private async Task<bool> DiffersFromInstalledAsync(string id, string version, string folder, CancellationToken cancellationToken)
    {
        if (!Directory.Exists(folder))
        {
            return false;
        }
        using var cache = new SourceCacheContext { NoCache = true };
        using var package = new MemoryStream();
        try
        {
            await DownloadAsync(id, version, package, cache, cancellationToken).ConfigureAwait(false);
        }
        catch (KeyNotFoundException)
        {
            return false;
        }
        package.Position = 0;
        using var reader = new PackageArchiveReader(package);
        var packed = reader.GetFiles()
            .Where(file => file.StartsWith(PluginFolder, StringComparison.OrdinalIgnoreCase) && !file.EndsWith('/'))
            .ToDictionary(file => file[PluginFolder.Length..], StringComparer.Ordinal);
        packed.Remove(PluginManifest.FileName);
        var installed = Directory.GetFiles(folder, "*", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(folder, file).Replace(Path.DirectorySeparatorChar, '/'))
            .Where(file => file != PluginManifest.FileName)
            .ToList();
        if (installed.Count != packed.Count || installed.Any(file => !packed.ContainsKey(file)))
        {
            return true;
        }
        foreach (var file in installed)
        {
            using var expected = new MemoryStream();
            using (var stream = reader.GetStream(packed[file]))
            {
                await stream.CopyToAsync(expected, cancellationToken).ConfigureAwait(false);
            }
            var actual = await File.ReadAllBytesAsync(Path.Combine(folder, file), cancellationToken).ConfigureAwait(false);
            if (!expected.GetBuffer().AsSpan(0, (int)expected.Length).SequenceEqual(actual))
            {
                return true;
            }
        }
        return false;
    }

    private async Task DownloadAsync(string id, string? version, Stream destination, SourceCacheContext cache, CancellationToken cancellationToken)
    {
        var wanted = version == null ? null : NuGetVersion.Parse(version);
        foreach (var source in Sources)
        {
            var find = await Repository.Factory.GetCoreV3(source).GetResourceAsync<FindPackageByIdResource>(cancellationToken).ConfigureAwait(false);
            if (find == null)
            {
                continue;
            }
            var versions = (await find.GetAllVersionsAsync(id, cache, NullLogger.Instance, cancellationToken).ConfigureAwait(false)).ToList();
            var chosen = wanted == null ? versions.Max() : versions.FirstOrDefault(available => available == wanted);
            if (chosen != null && await find.CopyNupkgToStreamAsync(id, chosen, destination, cache, NullLogger.Instance, cancellationToken).ConfigureAwait(false))
            {
                return;
            }
        }
        throw new KeyNotFoundException(version == null ? $"No source has the plugin {id}" : $"No source has version {version} of the plugin {id}");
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
        if (!PluginContract.Supports(manifest.AbstractionsVersion))
        {
            throw new InvalidDataException($"{id} is incompatible with this version of Naqel (needs plugin API {manifest.AbstractionsVersion}, supported {PluginContract.Version.ToString(3)})");
        }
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
