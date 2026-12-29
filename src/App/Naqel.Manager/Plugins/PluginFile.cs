using System.IO.Compression;
using System.Text.Json;
using Naqel.Plugins;
using NuGet.Packaging;
using NuGet.Versioning;

namespace Naqel.Manager;

/// <summary>
/// A plugin the user has as a file: its NuGet package, or a ZIP file of its folder, such as the one its project is built
/// into or an extracted package. Read from a copy of its own, which is deleted with it.
/// </summary>
public sealed class PluginFile : IDisposable
{
    /// <summary>The end of the copies' names, so that those left when Naqel was ended are found.</summary>
    internal const string Suffix = ".upload";

    private const string PackedFolder = "plugin/";
    private static readonly JsonSerializerOptions ManifestJson = new() { PropertyNameCaseInsensitive = true };

    private readonly ZipArchive _zip;

    private PluginFile(ZipArchive zip)
    {
        _zip = zip;
        var nuspec = zip.Entries.FirstOrDefault(entry => !entry.FullName.Contains('/', StringComparison.Ordinal) && entry.FullName.EndsWith(".nuspec", StringComparison.OrdinalIgnoreCase));
        // Some programs write folders with a backslash; a package's names are escaped, as addresses are
        var entries = zip.Entries.Select(entry => (Path: entry.FullName.Replace('\\', '/'), Entry: entry))
            .Select(entry => nuspec == null ? entry : (Path: Uri.UnescapeDataString(entry.Path), entry.Entry))
            .Where(entry => !entry.Path.EndsWith('/'))
            .ToList();
        // A folder may be in the file itself, or what's in it
        if (entries.Select(entry => entry.Path.Split('/', 2)).ToList() is [[var first, _], ..] parts && parts.All(part => part.Length == 2 && part[0] == first))
        {
            entries = [.. entries.Select(entry => (Path: entry.Path[(first.Length + 1)..], entry.Entry))];
        }

        var found = entries.Find(entry => entry.Path.Equals(PluginManifest.FileName, StringComparison.OrdinalIgnoreCase)).Entry
            ?? throw new InvalidDataException($"there's no {PluginManifest.FileName} in it");
        Manifest = ReadManifest(found);
        // A package, extracted or not, has the plugin in a folder of its own
        if (Has(entries, PackedFolder + Manifest.Assembly))
        {
            entries = [.. entries.Where(entry => entry.Path.StartsWith(PackedFolder, StringComparison.OrdinalIgnoreCase)).Select(entry => (Path: entry.Path[PackedFolder.Length..], entry.Entry))];
        }
        else if (!Has(entries, Manifest.Assembly))
        {
            throw new InvalidDataException($"its assembly {Manifest.Assembly} isn't in it");
        }
        // Naqel brings the contracts itself, which a build has beside the plugin
        Files = [.. entries.Where(entry => !entry.Path.Equals("Naqel.Abstractions.dll", StringComparison.OrdinalIgnoreCase)).Select(entry => (entry.Path, (Func<Stream>)entry.Entry.Open))];
        if (nuspec != null)
        {
            // As the catalog has it: the package's version is the plugin's
            using var stream = nuspec.Open();
            Manifest = Manifest with { Version = new NuspecReader(stream).GetVersion().ToNormalizedString() };
        }
    }

    /// <summary>The plugin's manifest.</summary>
    public PluginManifest Manifest { get; }

    // Its files, by their paths in the plugin's folder
    internal IReadOnlyList<(string Path, Func<Stream> Open)> Files { get; }

    /// <summary>
    /// Reads a plugin's file, keeping a copy of it in <paramref name="directory"/> meanwhile.
    /// </summary>
    /// <exception cref="InvalidDataException">It isn't a plugin this Naqel can load, and why, as the end of a sentence</exception>
    internal static async Task<PluginFile> OpenAsync(Stream content, string directory, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(directory);
        var copy = new FileStream(Path.Combine(directory, Guid.NewGuid().ToString("N") + Suffix), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 81920, FileOptions.DeleteOnClose | FileOptions.Asynchronous);
        ZipArchive? zip = null;
        try
        {
            await content.CopyToAsync(copy, cancellationToken).ConfigureAwait(false);
            copy.Position = 0;
            try
            {
                zip = new ZipArchive(copy, ZipArchiveMode.Read);
                _ = zip.Entries;
            }
            catch (InvalidDataException ex)
            {
                throw new InvalidDataException("it's neither a NuGet package nor a ZIP file", ex);
            }
            return new PluginFile(zip);
        }
        catch
        {
            zip?.Dispose();
            await copy.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <inheritdoc/>
    public void Dispose() => _zip.Dispose();

    private static bool Has(List<(string Path, ZipArchiveEntry Entry)> entries, string path) =>
        entries.Exists(entry => entry.Path.Equals(path, StringComparison.OrdinalIgnoreCase));

    private static PluginManifest ReadManifest(ZipArchiveEntry entry)
    {
        PluginManifest? manifest;
        try
        {
            using var stream = entry.Open();
            manifest = JsonSerializer.Deserialize<PluginManifest>(stream, ManifestJson);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"its {PluginManifest.FileName} isn't valid: {ex.Message}", ex);
        }
        if (manifest == null || manifest.Id.Length == 0 || manifest.Assembly.Length == 0)
        {
            throw new InvalidDataException($"its {PluginManifest.FileName} needs an id and an assembly");
        }
        if (!PluginCatalog.IsId(manifest.Id))
        {
            throw new InvalidDataException($"{manifest.Id} isn't a plugin's id, such as Company.Plugin");
        }
        if (!NuGetVersion.TryParse(manifest.Version, out _))
        {
            throw new InvalidDataException($"its {PluginManifest.FileName} needs a version, such as 1.0.0");
        }
        if (!PluginContract.Supports(manifest.AbstractionsVersion))
        {
            throw new InvalidDataException($"it's incompatible with this version of Naqel (needs plugin API {manifest.AbstractionsVersion}, supported {PluginContract.Version.ToString(3)})");
        }
        return manifest;
    }
}
