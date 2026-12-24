using System.Globalization;
using MonoTorrent;
using Naqel.Plugins;

namespace Naqel.Plugin.BitTorrent;

/// <summary>
/// A torrent's files, to choose from before it's added: what it holds as a view, and the files a job chose, by their
/// places in the torrent, from 0.
/// </summary>
internal static class TorrentFiles
{
    /// <summary>The setting a job's chosen files are kept as: their places in the torrent, separated by commas.</summary>
    public const string Setting = "files";

    /// <summary>What a torrent holds: its name, size and how many files, and its files to choose from where it has several.</summary>
    public static PluginView ViewOf(Torrent torrent, IReadOnlyList<SettingDefinition> jobSettings)
    {
        List<ViewBlock> blocks = [];
        if (torrent.Files.Count > 1)
        {
            var files = jobSettings.Single(setting => setting.Key == Setting);
            blocks.Add(new ItemsBlock(Setting, files.Title, TreeOf(torrent.Files)));
        }
        return new PluginView
        {
            Title = torrent.Name,
            Facts =
            [
                EngineFact.NumberOf("size", "Size", FactKind.Bytes, torrent.Size),
                EngineFact.NumberOf("files", "Files", FactKind.Count, torrent.Files.Count)
            ],
            Blocks = blocks
        };
    }

    /// <summary>What a torrent holds, of the files chosen where some are, for the user's rules for where it goes.</summary>
    public static JobContent ContentOf(Torrent torrent, IReadOnlySet<int>? chosen) => new()
    {
        Files = [.. torrent.Files.Where((_, place) => chosen?.Contains(place) != false).Select(file => new ContentFile(Path.GetFileName(file.Path.ToString().Replace('\\', '/')), file.Length))],
        Values = new Dictionary<string, string> { ["title"] = torrent.Name }
    };

    /// <summary>
    /// The places of the files <paramref name="settings"/> chose, or <c>null</c> for all of them; checked against
    /// <paramref name="count"/>, the files the torrent has, where that's known.
    /// </summary>
    /// <exception cref="ArgumentException">A place isn't one, or none is chosen</exception>
    public static IReadOnlySet<int>? ChosenOf(IReadOnlyDictionary<string, string> settings, int? count)
    {
        if (settings.GetValueOrDefault(Setting) is not { } value || string.IsNullOrWhiteSpace(value))
        {
            return null;
        }
        var chosen = new HashSet<int>();
        foreach (var place in value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!int.TryParse(place, NumberStyles.None, CultureInfo.InvariantCulture, out var index) || index >= count)
            {
                throw new ArgumentException($"'{place}' isn't one of the torrent's files");
            }
            chosen.Add(index);
        }
        return chosen.Count > 0 ? chosen : throw new ArgumentException("No file of the torrent is chosen");
    }

    /// <summary>The places of the files a job chose, or <c>null</c> for all, as where none of those it chose is there.</summary>
    public static IReadOnlySet<int>? ChosenOrAll(IReadOnlyDictionary<string, string> settings, int count)
    {
        try
        {
            // A magnet link's files weren't known when it was added, so a place may be none of them
            return ChosenOf(settings, count: null) is { } chosen && chosen.Any(place => place < count) ? chosen : null;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    // The files as a tree of their folders, folders first and each by name; a file is chosen as its place, and a folder
    // has an id of its own, which is never chosen
    private static List<ViewItem> TreeOf(IList<ITorrentFile> files)
    {
        var root = new Folder();
        for (var i = 0; i < files.Count; i++)
        {
            var parts = files[i].Path.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
            var folder = root;
            foreach (var part in parts[..^1])
            {
                folder = folder.Folders.TryGetValue(part, out var inside) ? inside : folder.Folders[part] = new Folder();
            }
            folder.Files.Add((i, parts.Length > 0 ? parts[^1] : files[i].Path, files[i].Length));
        }
        var folders = 0;
        return ItemsOf(root, ref folders);
    }

    private static List<ViewItem> ItemsOf(Folder folder, ref int folders)
    {
        var items = new List<ViewItem>();
        foreach (var (name, inside) in folder.Folders.OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase))
        {
            var id = $"folder-{folders++}";
            var children = ItemsOf(inside, ref folders);
            items.Add(new ViewItem(id, name) { Facts = [Size(inside.Length)], Children = children });
        }
        items.AddRange(folder.Files
            .OrderBy(file => file.Name, StringComparer.OrdinalIgnoreCase)
            .Select(file => new ViewItem(file.Index.ToString(CultureInfo.InvariantCulture), file.Name) { Facts = [Size(file.Length)] }));
        return items;
    }

    private static EngineFact Size(long bytes) => EngineFact.NumberOf("size", "Size", FactKind.Bytes, bytes);

    private sealed class Folder
    {
        public Dictionary<string, Folder> Folders { get; } = new(StringComparer.Ordinal);

        public List<(int Index, string Name, long Length)> Files { get; } = [];

        public long Length => Files.Sum(file => file.Length) + Folders.Values.Sum(folder => folder.Length);
    }
}
