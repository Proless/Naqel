using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Naqel.Contracts;
using Naqel.Manager;
using Naqel.Storage;

namespace Naqel.Application;

/// <summary>
/// Opens what's in a location to be read by whoever uses Naqel: a file as it is, a folder as a ZIP file.
/// </summary>
/// <param name="time">The clock</param>
internal sealed class LocationReader(TimeProvider time)
{
    private const string AnyType = "application/octet-stream";
    private const string ZipType = "application/zip";

    private readonly ZipChecksumCache _checksums = new();

    /// <summary>Opens a file.</summary>
    /// <exception cref="TransferException">It can't be read</exception>
    public async Task<LocationContent> OpenFileAsync(IStorage storage, StorageItem file, CancellationToken cancellationToken)
    {
        var source = storage.OpenRead(file);
        var info = await source.GetInfoAsync(cancellationToken).ConfigureAwait(false);
        var length = info.Length ?? file.Size;
        info = info with { Length = length };
        var seekable = length != null && info.Version != null;
        return new LocationContent(file.Name, AnyType, new FileContentStream(new FileReader(file.Path, source, info, time), length, seekable))
        {
            Length = length,
            Version = seekable ? HashOf(info.Version!) : null,
            Modified = info.LastModified ?? file.Modified
        };
    }

    /// <summary>Opens a folder, or all of a location, as a ZIP file with one folder in it that has everything.</summary>
    /// <param name="storage">The location's storage</param>
    /// <param name="path">The folder, or empty for all of the location</param>
    /// <param name="name">What the folder is called</param>
    /// <param name="cancellationToken">Stops looking what's in it</param>
    /// <exception cref="TransferException">The folder can't be read</exception>
    public async Task<LocationContent> OpenFolderAsync(IStorage storage, string path, string name, CancellationToken cancellationToken)
    {
        var items = new List<StorageItem>();
        // A location's own folder is made with the first thing saved there
        if (path.Length > 0 || await storage.GetAsync("", cancellationToken).ConfigureAwait(false) != null)
        {
            await AddAsync(items, storage, path, cancellationToken).ConfigureAwait(false);
        }
        return Zip(storage, items, path, name);
    }

    /// <summary>
    /// Opens several files and folders as a ZIP file with one folder in it, for the one they're all in, that has them where
    /// they are in that.
    /// </summary>
    /// <param name="storage">The location's storage</param>
    /// <param name="paths">The files and folders, none in another</param>
    /// <param name="title">What the location is called, which the ZIP file is too where it's what they're all in</param>
    /// <param name="cancellationToken">Stops looking for them</param>
    /// <exception cref="NaqelException">One of them isn't there</exception>
    /// <exception cref="TransferException">They can't be read</exception>
    public async Task<LocationContent> OpenArchiveAsync(IStorage storage, IReadOnlyList<string> paths, string title, CancellationToken cancellationToken)
    {
        var items = new List<StorageItem>();
        foreach (var chosen in paths.GroupBy(FolderOf))
        {
            var found = await FindAsync(storage, chosen.Key, [.. chosen], cancellationToken).ConfigureAwait(false);
            foreach (var path in chosen)
            {
                var item = found.GetValueOrDefault(path) ?? throw Errors.NotFound("locations.pathNotFound", ("path", path), ("name", title));
                if (!item.IsFolder)
                {
                    items.Add(item.Size != null ? item : await WithSizeAsync(storage, item, cancellationToken).ConfigureAwait(false));
                    continue;
                }
                items.Add(item);
                await AddAsync(items, storage, item.Path, cancellationToken).ConfigureAwait(false);
            }
        }
        // The folder that has all of them
        var folder = FolderOf(paths[0]);
        while (folder.Length > 0 && !paths.All(path => path.StartsWith(folder + "/", StringComparison.Ordinal)))
        {
            folder = FolderOf(folder);
        }
        return Zip(storage, items, folder, folder.Length > 0 ? folder[(folder.LastIndexOf('/') + 1)..] : title);
    }

    // Those of a folder: one asked for by itself, several by listing the folder once, as each may be a request
    private static async Task<Dictionary<string, StorageItem>> FindAsync(IStorage storage, string folder, string[] paths, CancellationToken cancellationToken)
    {
        var found = new Dictionary<string, StorageItem>(storage.Capabilities.IgnoresCase ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        if (paths is [var only])
        {
            if (await storage.GetAsync(only, cancellationToken).ConfigureAwait(false) is { } item)
            {
                found[only] = item;
            }
            return found;
        }
        try
        {
            await foreach (var item in storage.ListAsync(folder, recursive: false, cancellationToken).ConfigureAwait(false))
            {
                found.TryAdd(item.Path, item);
            }
        }
        catch (TransferException ex) when (ex.Kind == TransferErrorKind.NotFound)
        {
            // Gone with all that was in it
        }
        return found;
    }

    // Everything in a folder but what Naqel keeps there
    private static async Task AddAsync(List<StorageItem> items, IStorage storage, string folder, CancellationToken cancellationToken)
    {
        await foreach (var item in storage.ListAsync(folder, recursive: true, cancellationToken).ConfigureAwait(false))
        {
            if (!StorageLocations.IsNaqels(item.Path))
            {
                items.Add(item.IsFolder || item.Size != null ? item : await WithSizeAsync(storage, item, cancellationToken).ConfigureAwait(false));
            }
        }
    }

    private LocationContent Zip(IStorage storage, List<StorageItem> items, string path, string name)
    {
        name = SafeNames.Of(name);
        // The same each time, whatever order the storage lists them in
        items.Sort((a, b) => string.CompareOrdinal(a.Path, b.Path));
        var inside = path.Length == 0 ? 0 : path.Length + 1;
        ZipEntry[] entries = [new ZipEntry(name + "/", 0, null), .. items.Select(item => new ZipEntry(
            $"{name}/{item.Path[inside..]}{(item.IsFolder ? "/" : "")}", item.IsFolder ? 0 : item.Size!.Value, item.Modified))];
        var layout = new ZipLayout(entries);
        var version = items.TrueForAll(item => item.IsFolder || VersionOf(item) != null)
            ? layout.VersionWith(["", .. items.Select(item => item.IsFolder ? "" : VersionOf(item)!)])
            : null;
        FileReader Open(int entry)
        {
            // The first is the folder itself
            var item = items[entry - 1];
            return new FileReader(item.Path, storage.OpenRead(item), new SourceInfo { Length = item.Size, LastModified = item.Modified }, time);
        }
        var content = new ZipContentStream(layout, entries, version == null ? new ZipChecksums() : _checksums.Of(version), Open, seekable: version != null);
        return new LocationContent(name + ".zip", ZipType, content) { Length = layout.Length, Version = version, Modified = items.Max(item => item.Modified) };
    }

    private static async Task<StorageItem> WithSizeAsync(IStorage storage, StorageItem file, CancellationToken cancellationToken)
    {
        var info = await storage.OpenRead(file).GetInfoAsync(cancellationToken).ConfigureAwait(false);
        return info.Length is { } length
            ? file with { Size = length, Modified = file.Modified ?? info.LastModified }
            : throw new TransferException($"The size of '{file.Path}' isn't known", TransferErrorKind.Unsupported, side: TransferSide.Source);
    }

    private static string FolderOf(string path) => path[..Math.Max(0, path.LastIndexOf('/'))];

    // A server may call a version weak while the file is young, and the same strong later
    private static string? VersionOf(StorageItem file) =>
        file.Version is { } version ? version.StartsWith("W/", StringComparison.Ordinal) ? version[2..] : version
        : file.Modified?.UtcTicks.ToString(CultureInfo.InvariantCulture);

    // A storage's version may be anything, and say more than whoever reads the file is to know
    private static string HashOf(string version) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(version)).AsSpan(0, 16));
}
