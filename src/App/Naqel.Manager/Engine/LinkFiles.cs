using System.Security.Cryptography;
using System.Text;
using Naqel.Plugins;

namespace Naqel.Manager;

/// <summary>
/// The files a link resolves to, to choose from before its transfer is added: what it holds as a view, and the files a transfer
/// chose. A file is chosen as a hash of its path, not its place, as a site can list a folder in another order the next
/// time, and a path may have a comma.
/// </summary>
internal static class LinkFiles
{
    /// <summary>The setting a transfer's chosen files are kept as, separated by commas.</summary>
    public const string Setting = "files";

    /// <summary>The most files listed to choose from; a link to more is downloaded whole.</summary>
    public const int MostListed = 2_000;

    /// <summary>The setting, among those of a transfer of Naqel's own engine.</summary>
    public static SettingDefinition Definition { get; } = new(Setting, "Files", SettingKind.Choice) { Multiple = true };

    /// <summary>
    /// What a link holds, from no more than its resolver says while resolving it: a file's name and size, or how many
    /// files, their size and the files to choose from. <c>null</c> when that's nothing.
    /// </summary>
    public static async Task<PluginView?> ViewOfAsync(IAsyncEnumerable<ResolvedSource> sources, CancellationToken cancellationToken)
    {
        var files = new List<ResolvedSource>();
        await foreach (var source in sources.WithCancellation(cancellationToken).ConfigureAwait(false))
        {
            if (files.Count == MostListed)
            {
                return new PluginView
                {
                    Blocks =
                    [
                        new NoticeBlock(NoticeTone.Info, "File selection unavailable")
                        {
                            Text = "The link contains too many files to list. All files will be transferred.",
                            Key = "notices.tooManyFiles"
                        }
                    ]
                };
            }
            files.Add(source);
        }

        if (files is [var only])
        {
            return NameOf(only) is { Length: > 0 } name ? new PluginView { Title = name, Facts = SizeOf(files) } : null;
        }
        return files.Count == 0 ? null : new PluginView
        {
            Title = FolderOf(files),
            Facts = [.. SizeOf(files), Fact.NumberOf("files", "Files", FactKind.Count, files.Count)],
            Blocks = [new ItemsBlock(Setting, Definition.Title, TreeOf(files))]
        };
    }

    /// <summary>
    /// What the files a transfer chose are chosen as, or <c>null</c> for all of them.
    /// </summary>
    public static IReadOnlySet<string>? ChosenOf(IReadOnlyDictionary<string, string> settings) =>
        settings.GetValueOrDefault(Setting) is { } value && !string.IsNullOrWhiteSpace(value)
            ? value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet(StringComparer.Ordinal)
            : null;

    /// <summary>What a file is chosen as.</summary>
    public static string IdOf(ResolvedSource file) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(file.Path.Length > 0 ? file.Path : NameOf(file))))[..12];

    // The files as a tree of their folders, folders first and each by name; a folder's id is never chosen
    private static List<ViewItem> TreeOf(List<ResolvedSource> files)
    {
        var root = new Folder();
        // Files of the same path are chosen together, so they're listed once
        foreach (var file in files.DistinctBy(IdOf))
        {
            var folder = root;
            foreach (var part in file.Path.Split('/', StringSplitOptions.RemoveEmptyEntries).SkipLast(1))
            {
                folder = folder.Folders.TryGetValue(part, out var inside) ? inside : folder.Folders[part] = new Folder();
            }
            folder.Files.Add(file);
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
            items.Add(new ViewItem(id, name) { Children = ItemsOf(inside, ref folders), Facts = SizeOf(inside.All) });
        }
        items.AddRange(folder.Files.OrderBy(NameOf, StringComparer.OrdinalIgnoreCase).Select(file => new ViewItem(IdOf(file), NameOf(file))
        {
            Facts = SizeOf([file]),
            Link = file.Link,
            Folder = file.Path.LastIndexOf('/') is > 0 and var slash ? file.Path[..slash] : ""
        }));
        return items;
    }

    // Their size together, where it's known of each
    private static IReadOnlyList<Fact> SizeOf(IReadOnlyCollection<ResolvedSource> files) =>
        files.All(file => file.Info?.Length != null) ? [Fact.NumberOf("size", "Size", FactKind.Bytes, files.Sum(file => file.Info!.Length!.Value))] : [];

    private static string NameOf(ResolvedSource file) =>
        file.Path.Length > 0 ? file.Path[(file.Path.LastIndexOf('/') + 1)..] : file.Info?.Name ?? "";

    // The folder that holds them all, or null
    private static string? FolderOf(List<ResolvedSource> files)
    {
        var folders = files.Select(file => file.Path.IndexOf('/', StringComparison.Ordinal) is > 0 and var slash ? file.Path[..slash] : "").Distinct(StringComparer.Ordinal).ToList();
        return folders is [{ Length: > 0 } folder] ? folder : null;
    }

    private sealed class Folder
    {
        public Dictionary<string, Folder> Folders { get; } = new(StringComparer.Ordinal);

        public List<ResolvedSource> Files { get; } = [];

        public IReadOnlyCollection<ResolvedSource> All => [.. Files, .. Folders.Values.SelectMany(folder => folder.All)];
    }
}
