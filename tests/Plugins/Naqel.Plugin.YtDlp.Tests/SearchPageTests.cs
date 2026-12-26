using Naqel.Plugins;

namespace Naqel.Plugin.YtDlp.Tests;

/// <summary>
/// The plugin's search page with a fake yt-dlp and fake pictures: what it shows before a search and after one, what it
/// runs yt-dlp with, and the links it hands to New.
/// </summary>
public sealed class SearchPageTests : IAsyncDisposable
{
    private readonly string _temp = Path.Combine(Path.GetTempPath(), "NaqelYtDlpSearchTests", Guid.NewGuid().ToString("N"));
    private readonly FakeYtDlp _ytDlp = new();
    private readonly FakePictures _pictures = new();
    private readonly Localizer _localizer = new();
    private readonly YtDlpEngine _engine;

    public SearchPageTests()
    {
        var tools = new YtDlpTools(Path.Combine(_temp, "tools"), new HttpClient(new FakeReleases(ToolPlatform.Current)), _ytDlp, sources: FakeReleases.Sources);
        _engine = new YtDlpEngine(key => key == YtDlpPlugin.AutoUpdateSetting ? "false" : null, tools, _ytDlp, _temp, new HttpClient(_pictures), new LateAccounts(), new FakeEntries(), _localizer, new Browsers(new Dictionary<string, IReadOnlyList<string>>()));
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private SearchPage Page => new(_engine, _localizer);

    public async ValueTask DisposeAsync()
    {
        await _engine.DisposeAsync();
        if (Directory.Exists(_temp))
        {
            Directory.Delete(_temp, recursive: true);
        }
    }

    [Fact]
    public async Task Before_a_search_it_has_a_field_and_its_button_and_says_what_it_does_without_running_yt_dlp()
    {
        Assert.Equal((SearchPage.Key, "Search videos", PageIcon.Search, false), (SearchPage.Page.Key, SearchPage.Page.Title, SearchPage.Page.Icon, SearchPage.Page.Live));

        var shown = await Page.ShowAsync(new PageRequest(), Token);

        Assert.Equal(["fields", "actions", "text"], Kinds(shown.View!));
        var field = Assert.Single(Assert.IsType<FieldsBlock>(shown.View!.Blocks[0]).Fields);
        Assert.Equal((SearchPage.QueryField, SettingKind.Text, ""), (field.Key, field.Kind, field.Default));
        var button = Assert.Single(Assert.IsType<ActionsBlock>(shown.View.Blocks[1]).Actions);
        Assert.Equal((SearchPage.SearchAction, ActionKind.Primary), (button.Key, button.Kind));
        Assert.Equal("texts.searchFirst", Assert.IsType<TextBlock>(shown.View.Blocks[2]).Key);
        Assert.Empty(shown.Links);
        Assert.Null(shown.Message);
        Assert.Empty(_ytDlp.Calls);
    }

    [Fact]
    public async Task A_search_lists_the_videos_found_on_YouTube_each_by_its_link_with_its_picture_once()
    {
        var shown = await Page.ShowAsync(new PageRequest { Action = SearchPage.SearchAction, Values = new Dictionary<string, string> { [SearchPage.QueryField] = "  cats -and dogs " } }, Token);

        // The search after the options, so what's typed is never one
        var search = Assert.Single(_ytDlp.Calls, call => call.Contains("--dump-single-json"));
        Assert.Equal(["--flat-playlist", "--dump-single-json", "--", "ytsearch20:cats -and dogs"], search.TakeLast(4));
        Assert.Contains("--ignore-config", search);
        Assert.Equal(["fields", "actions", "table"], Kinds(shown.View!));
        Assert.Equal("cats -and dogs", Assert.Single(Assert.IsType<FieldsBlock>(shown.View!.Blocks[0]).Fields).Default);

        var table = Assert.IsType<TableBlock>(shown.View.Blocks[2]);
        Assert.Equal((SearchPage.ResultsTable, "No video was found."), (table.Key, table.Empty));
        Assert.Equal([("title", FactKind.Text), ("channel", FactKind.Text), ("duration", FactKind.Duration), ("views", FactKind.Count)],
            table.Columns.Select(column => (column.Key, column.Kind)));
        Assert.Equal(SearchPage.DownloadAction, Assert.Single(table.Actions).Key);
        // A video by its link, or else its id, once; one that has neither isn't there
        Assert.Equal(["https://www.youtube.com/watch?v=f0", "https://www.youtube.com/watch?v=f%201"], table.Rows.Select(row => row.Id));
        Assert.Equal(["First find", "A channel", null, null], table.Rows[0].Cells.Select(cell => cell.Text));
        Assert.Equal([null, null, 212, 1234], table.Rows[0].Cells.Select(cell => cell.Number));
        Assert.Equal(["Second find", "Someone", null, null], table.Rows[1].Cells.Select(cell => cell.Text));
        Assert.All(table.Rows[1].Cells, cell => Assert.Null(cell.Number));

        // The smallest picture wide enough, fetched by Naqel; none where there's none
        Assert.Equal(("image/jpeg", "/f0/fits.jpg"), (table.Rows[0].ImageType, System.Text.Encoding.UTF8.GetString(table.Rows[0].Image.Span)));
        Assert.Equal((null, 0), (table.Rows[1].ImageType, table.Rows[1].Image.Length));
        Assert.Equal([new Uri("https://pictures.test/f0/fits.jpg")], _pictures.Requests);
    }

    [Fact]
    public async Task Download_hands_a_found_videos_link_to_New_keeping_what_the_page_shows()
    {
        var handed = await Page.ShowAsync(new PageRequest { Action = SearchPage.DownloadAction, Rows = ["https://www.youtube.com/watch?v=f0"] }, Token);

        Assert.Equal([new Uri("https://www.youtube.com/watch?v=f0")], handed.Links);
        Assert.Equal((null, null), (handed.View, handed.Message));
        Assert.Empty(_ytDlp.Calls);
    }

    [Fact]
    public async Task Nothing_found_says_so()
    {
        _ytDlp.Search = """{"_type": "playlist", "entries": []}""";

        var shown = await Page.ShowAsync(new PageRequest { Action = SearchPage.SearchAction, Values = new Dictionary<string, string> { [SearchPage.QueryField] = "nothing" } }, Token);

        Assert.Empty(Assert.IsType<TableBlock>(shown.View!.Blocks[2]).Rows);
        Assert.Empty(_pictures.Requests);
    }

    [Theory]
    [InlineData(SearchPage.SearchAction, "", null, "noQuery", "Type what to search for")]
    [InlineData(SearchPage.SearchAction, "   ", null, "noQuery", "Type what to search for")]
    [InlineData(SearchPage.DownloadAction, "", null, "notAVideo", "Not a video link")]
    [InlineData(SearchPage.DownloadAction, "", "file:///etc/passwd", "notAVideo", "Not a video link")]
    [InlineData(SearchPage.DownloadAction, "", "not a link", "notAVideo", "Not a video link")]
    [InlineData("upload", "cats", null, "noSuchButton", "The page has no button upload")]
    public async Task What_it_cant_do_is_refused_in_Naqels_language_without_running_yt_dlp(string action, string query, string? row, string key, string english)
    {
        var refused = await Assert.ThrowsAsync<ArgumentException>(() =>
            Page.ShowAsync(new PageRequest { Action = action, Rows = row == null ? [] : [row], Values = new Dictionary<string, string> { [SearchPage.QueryField] = query } }, Token));
        Assert.Equal(english, refused.Message);

        _localizer.Messages[key] = "In another language";
        refused = await Assert.ThrowsAsync<ArgumentException>(() =>
            Page.ShowAsync(new PageRequest { Action = action, Rows = row == null ? [] : [row], Values = new Dictionary<string, string> { [SearchPage.QueryField] = query } }, Token));
        Assert.Equal("In another language", refused.Message);
        Assert.Empty(_ytDlp.Calls);
    }

    [Fact]
    public async Task What_yt_dlp_says_went_wrong_fails_the_search()
    {
        _ytDlp.Error = "Unable to download API page: HTTP Error 429: Too Many Requests";

        var failed = await Assert.ThrowsAsync<TransferException>(() =>
            Page.ShowAsync(new PageRequest { Action = SearchPage.SearchAction, Values = new Dictionary<string, string> { [SearchPage.QueryField] = "cats" } }, Token));

        Assert.Equal((TransferErrorKind.RateLimited, "Unable to download API page: HTTP Error 429: Too Many Requests"), (failed.Kind, failed.Message));
    }

    [Fact]
    public async Task What_yt_dlp_says_that_isnt_a_list_fails_the_search()
    {
        _ytDlp.Search = "not JSON";

        var failed = await Assert.ThrowsAsync<TransferException>(() =>
            Page.ShowAsync(new PageRequest { Action = SearchPage.SearchAction, Values = new Dictionary<string, string> { [SearchPage.QueryField] = "cats" } }, Token));

        Assert.Equal(TransferErrorKind.Protocol, failed.Kind);
    }

    private static string[] Kinds(PluginView view) =>
    [
        .. view.Blocks.Select(block => block switch
        {
            FieldsBlock => "fields",
            ActionsBlock => "actions",
            TextBlock => "text",
            TableBlock => "table",
            _ => block.GetType().Name
        })
    ];
}
