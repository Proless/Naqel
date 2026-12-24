using System.Globalization;
using System.Text.RegularExpressions;
using Naqel.Contracts;
using Naqel.Manager;
using Naqel.Storage;

namespace Naqel.Application;

/// <summary>
/// A location's trash: a folder at its top (<see cref="StorageLocations.TrashFolder"/>), where each thing deleted is in a
/// folder of its own, at the path it had. That folder's name says when it was deleted and how deep the path is, so all
/// there is to know is in the storage itself, whatever kind it is, and moving it back restores it.
/// </summary>
internal static partial class Trash
{
    /// <summary>Where <paramref name="path"/> goes as it's deleted.</summary>
    public static string PathFor(string path, DateTimeOffset now) => string.Create(CultureInfo.InvariantCulture,
        $"{StorageLocations.TrashFolder}/{now.UtcDateTime:yyyyMMddHHmmss}-{RelativePath.Split(path).Count}-{Guid.NewGuid().ToString("N")[..8]}/{path}");

    /// <summary>Whether <paramref name="path"/> is the trash, or in it, whatever case a storage takes it in.</summary>
    public static bool Holds(string path) => path.Split('/')[0].Equals(StorageLocations.TrashFolder, StringComparison.OrdinalIgnoreCase);

    /// <summary>What's in the trash, the latest first.</summary>
    public static async Task<IReadOnlyList<TrashedItem>> ListAsync(IStorage storage, CancellationToken cancellationToken)
    {
        if (await storage.GetAsync(StorageLocations.TrashFolder, cancellationToken).ConfigureAwait(false) is not { IsFolder: true })
        {
            return [];
        }
        var items = new List<TrashedItem>();
        await foreach (var folder in storage.ListAsync(StorageLocations.TrashFolder, recursive: false, cancellationToken).ConfigureAwait(false))
        {
            if (await ReadAsync(storage, folder.Name, cancellationToken).ConfigureAwait(false) is var (item, trashed))
            {
                items.Add(trashed with { Size = item.IsFolder ? null : item.Size });
            }
        }
        return [.. items.OrderByDescending(item => item.Deleted).ThenBy(item => item.Path, StringComparer.CurrentCultureIgnoreCase)];
    }

    /// <summary>One thing in the trash, by its id, as the storage has it and as it was, or <c>null</c>.</summary>
    public static async Task<(StorageItem Item, TrashedItem Trashed)?> ReadAsync(IStorage storage, string id, CancellationToken cancellationToken)
    {
        if (Id().Match(id) is not { Success: true } match || !DateTimeOffset.TryParseExact(match.Groups[1].Value, "yyyyMMddHHmmss", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var deleted))
        {
            return null;
        }
        var top = $"{StorageLocations.TrashFolder}/{id}";
        if (await storage.GetAsync(top, cancellationToken).ConfigureAwait(false) is not { IsFolder: true })
        {
            return null;
        }
        // Down the path it had, a folder at a time, as there's nothing else in them
        StorageItem? item = null;
        for (var depth = int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture); depth > 0; depth--)
        {
            StorageItem? child = null;
            await foreach (var each in storage.ListAsync(item?.Path ?? top, recursive: false, cancellationToken).ConfigureAwait(false))
            {
                child = each;
                break;
            }
            if (child is null || depth > 1 && !child.IsFolder)
            {
                return null;
            }
            item = child;
        }
        return item == null ? null : (item, new TrashedItem(id, item.Name, item.Path[(top.Length + 1)..], item.IsFolder, deleted));
    }

    [GeneratedRegex("^([0-9]{14})-([1-9][0-9]{0,3})-[0-9a-f]{8}$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Id();
}
