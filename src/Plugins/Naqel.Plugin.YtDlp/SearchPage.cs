using Naqel.Plugins;

namespace Naqel.Plugin.YtDlp;

/// <summary>
/// The plugin's page that searches YouTube with yt-dlp: a field for what to look for and a button, then the videos found,
/// each with its picture, channel, duration and views, and a button that hands its link to New transfer, which adds it; the page
/// adds nothing itself.
/// </summary>
public sealed class SearchPage(YtDlpEngine engine, IPluginLocalizer localizer)
{
    /// <summary>The page's key.</summary>
    public const string Key = "search";

    /// <summary>The field for what to look for.</summary>
    public const string QueryField = "query";

    /// <summary>The button that searches.</summary>
    public const string SearchAction = "search";

    /// <summary>A found video's button that hands its link over, pressed with its link.</summary>
    public const string DownloadAction = "download";

    /// <summary>The key of the table of the videos found.</summary>
    public const string ResultsTable = "results";

    /// <summary>The page, as the side bar names it.</summary>
    public static PluginPage Page { get; } = new(Key, "Search videos", PageIcon.Search)
    {
        Description = "Find videos on YouTube, and download those you choose."
    };

    private static readonly IReadOnlyList<TableColumn> Columns =
    [
        new("title", "Video", FactKind.Text),
        new("channel", "Channel", FactKind.Text),
        new("duration", "Duration", FactKind.Duration),
        new("views", "Views", FactKind.Count)
    ];

    /// <summary>Shows the page: before a search, after one, or hands a found video over.</summary>
    /// <exception cref="ArgumentException">Nothing's typed to search for, or a button that isn't there</exception>
    /// <exception cref="TransferException">yt-dlp can't search, saying why</exception>
    public async Task<PageResponse> ShowAsync(PageRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var query = request.Values.GetValueOrDefault(QueryField)?.Trim() ?? "";
        switch (request.Action)
        {
            case null:
                return new PageResponse { View = ViewOf(query, found: null) };
            case SearchAction:
                if (query.Length == 0)
                {
                    throw new ArgumentException(localizer.Format("noQuery", "Type what to search for"));
                }
                return new PageResponse { View = ViewOf(query, await engine.SearchAsync(query, cancellationToken).ConfigureAwait(false)) };
            case DownloadAction:
                // The link of a video it found, which comes back from the UI
                if (request.Rows is not [var row] || !Uri.TryCreate(row, UriKind.Absolute, out var link) || (link.Scheme != Uri.UriSchemeHttps && link.Scheme != Uri.UriSchemeHttp))
                {
                    throw new ArgumentException(localizer.Format("notAVideo", "Not a video link"));
                }
                return new PageResponse { Links = [link] };
            default:
                throw new ArgumentException(localizer.Format("noSuchButton", "The page has no button {button}",
                    new Dictionary<string, object?> { ["button"] = request.Action }));
        }
    }

    // The field and its button, and below them what to do, or what was found
    private static PluginView ViewOf(string query, IReadOnlyList<FoundVideo>? found) => new()
    {
        Blocks =
        [
            new FieldsBlock([new SettingDefinition(QueryField, "Search for", SettingKind.Text) { Default = query }]),
            new ActionsBlock([new ViewAction(SearchAction, "Search") { Kind = ActionKind.Primary }]),
            found == null
                ? new TextBlock("yt-dlp searches YouTube, and Naqel gets the pictures of the videos it finds. Download adds a video to a new transfer.") { Key = "texts.searchFirst" }
                : new TableBlock(ResultsTable, "Videos found", Columns, [.. found.Select(RowOf)])
                {
                    Empty = "No video was found.",
                    Actions = [new ViewAction(DownloadAction, "Download")]
                }
        ]
    };

    private static TableRow RowOf(FoundVideo video) => new(video.Link.AbsoluteUri,
    [
        TableCell.TextOf(video.Title),
        TableCell.TextOf(video.Channel),
        video.Duration is { } duration ? TableCell.NumberOf(duration) : new TableCell(),
        video.Views is { } views ? TableCell.NumberOf(views) : new TableCell()
    ])
    {
        Image = video.Image,
        ImageType = video.ImageType
    };
}
