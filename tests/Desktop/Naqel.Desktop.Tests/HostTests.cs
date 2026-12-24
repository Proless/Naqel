using System.Text.Json;
using Naqel.Contracts;
using Naqel.Desktop.Host;
using Naqel.Desktop.Integration;
using Naqel.Plugins;

namespace Naqel.Desktop.Tests;

/// <summary>
/// What the app does for the web UI in its window: the bridge's messages and answers, links handed over once the page
/// listens, what the user is told while the page isn't looked at, and which pages the window keeps.
/// </summary>
public sealed class HostTests
{
    private readonly FakeHost _host = new();
    private readonly List<string> _scripts = [];
    private readonly DesktopBridge _bridge;

    public HostTests() => _bridge = new DesktopBridge(_host, script =>
    {
        _scripts.Add(script);
        return Task.CompletedTask;
    });

    // What the page's window.naqelHost was called with: the function and its arguments as JSON
    private (string Function, JsonElement[] Arguments) Called(int index)
    {
        var script = _scripts[index];
        const string prefix = "window.naqelHost && window.naqelHost.";
        Assert.StartsWith(prefix, script, StringComparison.Ordinal);
        Assert.EndsWith(");", script, StringComparison.Ordinal);
        var open = script.IndexOf('(', StringComparison.Ordinal);
        var function = script[prefix.Length..open];
        var arguments = JsonSerializer.Deserialize<JsonElement[]>("[" + script[(open + 1)..^2] + "]")!;
        return (function, arguments);
    }

    [Fact]
    public async Task A_picked_folder_is_answered_with_its_path_and_its_link()
    {
        var folder = Path.Combine(Path.GetTempPath(), "Naqel downloads");
        _host.Folder = folder;
        await _bridge.ReceiveAsync("""{"id":7,"call":"pickFolder","title":"Save to"}""");

        Assert.Equal(["Save to"], _host.PickerTitles);
        var (function, arguments) = Called(0);
        Assert.Equal("answer", function);
        Assert.Equal(7, arguments[0].GetInt32());
        Assert.Equal(folder, arguments[1].GetProperty("path").GetString());
        Assert.Equal(new Uri(folder + Path.DirectorySeparatorChar).AbsoluteUri, arguments[1].GetProperty("uri").GetString());
        Assert.EndsWith("/", arguments[1].GetProperty("uri").GetString(), StringComparison.Ordinal);
        Assert.Equal(JsonValueKind.Null, arguments[2].ValueKind);

        // None picked
        _host.Folder = null;
        await _bridge.ReceiveAsync("""{"id":8,"call":"pickFolder"}""");
        Assert.Equal(JsonValueKind.Null, Called(1).Arguments[1].ValueKind);
    }

    [Fact]
    public async Task Files_are_picked_with_their_names_and_the_links_jobs_read_them_by()
    {
        var report = Path.Combine(Path.GetTempPath(), "my files", "report #1.pdf");
        var photo = Path.Combine(Path.GetTempPath(), "photo.jpg");
        _host.Files = [report, photo];
        await _bridge.ReceiveAsync("""{"id":3,"call":"pickFiles","title":"Upload"}""");
        _host.Files = [];
        await _bridge.ReceiveAsync("""{"id":4,"call":"pickFiles"}""");
        _host.Files = ["relative/file.txt"];
        await _bridge.ReceiveAsync("""{"id":5,"call":"pickFiles"}""");

        Assert.Equal(["Upload", "Choose files", "Choose files"], _host.PickerTitles);
        var picked = Called(0).Arguments[1].EnumerateArray().ToList();
        Assert.Equal([report, photo], picked.Select(file => file.GetProperty("path").GetString()));
        Assert.Equal(["report #1.pdf", "photo.jpg"], picked.Select(file => file.GetProperty("name").GetString()));
        Assert.Equal(new Uri(report).AbsoluteUri, picked[0].GetProperty("uri").GetString());
        Assert.Contains("%23", picked[0].GetProperty("uri").GetString(), StringComparison.Ordinal);
        Assert.Equal(0, Called(1).Arguments[1].GetArrayLength());
        Assert.False(string.IsNullOrEmpty(Called(2).Arguments[2].GetString()));
    }

    [Fact]
    public async Task What_it_answers_stays_data_in_the_script()
    {
        // A folder with what would end a string or the script, were it pasted in as it is
        _host.Folder = Path.Combine(Path.GetTempPath(), "a\"); alert('x'); //</script>");
        await _bridge.ReceiveAsync("""{"id":1,"call":"pickFolder"}""");

        Assert.DoesNotContain("</script>", _scripts[0], StringComparison.Ordinal);
        Assert.DoesNotContain("alert('x')", _scripts[0], StringComparison.Ordinal);
        Assert.Equal(_host.Folder, Called(0).Arguments[1].GetProperty("path").GetString());
    }

    [Fact]
    public async Task The_desktop_options_are_read_and_switched()
    {
        await _bridge.ReceiveAsync("""{"id":1,"call":"desktopOptions"}""");
        var options = Called(0).Arguments[1];
        Assert.True(options.GetProperty("canStartWithSystem").GetBoolean());
        Assert.False(options.GetProperty("startsWithSystem").GetBoolean());

        await _bridge.ReceiveAsync("""{"id":2,"call":"setDesktopOption","option":"startsWithSystem","value":true}""");
        Assert.True(_host.Integration.StartsWithSystem);
        Assert.True(Called(1).Arguments[1].GetProperty("startsWithSystem").GetBoolean());
        await _bridge.ReceiveAsync("""{"id":3,"call":"setDesktopOption","option":"opensTorrents","value":true}""");
        Assert.True(_host.Integration.OpensTorrents);

        // What the system refuses, or isn't an option, is answered as an error
        _host.Integration.Refuse = true;
        await _bridge.ReceiveAsync("""{"id":4,"call":"setDesktopOption","option":"opensTorrents","value":false}""");
        Assert.Equal("Access to the registry key is denied.", Called(3).Arguments[2].GetString());
        await _bridge.ReceiveAsync("""{"id":5,"call":"setDesktopOption","option":"somethingElse","value":true}""");
        Assert.Equal("There's no such option", Called(4).Arguments[2].GetString());
    }

    [Fact]
    public async Task Links_wait_until_the_page_listens()
    {
        await _bridge.HandOverAsync(["https://example.test/a.iso"]);
        await _bridge.HandOverAsync(["https://example.test/b.iso", "magnet:?xt=urn:btih:abc"]);
        Assert.Empty(_scripts);

        await _bridge.ReceiveAsync("""{"call":"ready"}""");
        Assert.Equal(2, _scripts.Count);
        Assert.Equal("links", Called(0).Function);
        Assert.Equal(["https://example.test/a.iso"], Called(0).Arguments[0].EnumerateArray().Select(link => link.GetString()));
        Assert.Equal(["https://example.test/b.iso", "magnet:?xt=urn:btih:abc"], Called(1).Arguments[0].EnumerateArray().Select(link => link.GetString()));

        // While it listens they go at once; a new page listens once it says so
        await _bridge.HandOverAsync(["https://example.test/c.iso"]);
        Assert.Equal(3, _scripts.Count);
        _bridge.PageChanged();
        await _bridge.HandOverAsync(["https://example.test/d.iso"]);
        Assert.Equal(3, _scripts.Count);
        await _bridge.ReceiveAsync("""{"call":"ready"}""");
        Assert.Equal(4, _scripts.Count);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[1, 2]")]
    [InlineData("""{"id":1}""")]
    [InlineData("""{"call":"pickFolder"}""")]
    public async Task What_it_doesnt_understand_or_needs_no_answer_is_answered_with_nothing(string message)
    {
        _host.Folder = Path.GetTempPath();
        await _bridge.ReceiveAsync(message);
        Assert.Empty(_scripts);
    }

    [Fact]
    public async Task A_folder_that_isnt_a_full_path_is_answered_as_an_error()
    {
        // A picker can hand back what isn't a full path on this system, such as a Linux path on Windows
        _host.Folder = "relative/folder";
        await _bridge.ReceiveAsync("""{"id":9,"call":"pickFolder"}""");
        var (function, arguments) = Called(0);
        Assert.Equal("answer", function);
        Assert.Equal(JsonValueKind.Null, arguments[1].ValueKind);
        Assert.False(string.IsNullOrEmpty(arguments[2].GetString()));
    }

    [Fact]
    public async Task An_unknown_call_is_answered_as_an_error()
    {
        await _bridge.ReceiveAsync("""{"id":3,"call":"formatDisk"}""");
        Assert.Equal("The app doesn't know 'formatDisk'", Called(0).Arguments[2].GetString());
    }

    [Fact]
    public void The_user_is_told_of_downloads_that_end_and_questions()
    {
        var job = new JobInfo { Id = "1", Reference = new Uri("https://example.test/files/movie%20night.mkv"), Destination = new Uri("file:///downloads/"), Engine = "naqel" };
        Assert.Equal(("Transfer completed", "movie night.mkv"), DesktopEvents.NotificationOf(new JobChanged { Kind = JobEventKind.Completed, Job = job }));
        // One added from a list is called what the list calls it
        var listed = job with { Reference = new Uri("https://example.test/watch?v=1"), Data = new Dictionary<string, string> { ["title"] = "Movie night" } };
        Assert.Equal(("Transfer completed", "Movie night"), DesktopEvents.NotificationOf(new JobChanged { Kind = JobEventKind.Completed, Job = listed }));
        var failed = job with { Error = new JobError(TransferErrorKind.Network, "The connection was reset", true) };
        Assert.Equal(("Transfer failed", "movie night.mkv: The connection was reset"), DesktopEvents.NotificationOf(new JobChanged { Kind = JobEventKind.Failed, Job = failed }));
        var question = new InteractionInfo("q1", new InteractionRequest("questions.password", "This link needs a password", new PluginView()), DateTimeOffset.UnixEpoch);
        Assert.Equal(("Naqel needs your answer", "This link needs a password"), DesktopEvents.NotificationOf(new InteractionAsked { Interaction = question }));
        Assert.Null(DesktopEvents.NotificationOf(new JobChanged { Kind = JobEventKind.Started, Job = job }));
        Assert.Null(DesktopEvents.NotificationOf(new LocationsChanged()));

        Assert.Equal("example.test", DesktopEvents.NameOf(new Uri("https://example.test/")));
    }

    [Theory]
    [InlineData("http://127.0.0.1:5123/transfers", true, true)]
    [InlineData("http://127.0.0.1:5123/transfers", false, false)]
    [InlineData("http://nas:8080/transfers", true, false)]
    [InlineData("http://nas:8080/transfers", false, false)]
    [InlineData(null, true, false)]
    public void Only_this_computers_page_talks_to_the_app_never_a_servers(string? page, bool localShown, bool talks) =>
        Assert.Equal(talks, WebWindow.TalksToApp(new Uri("http://127.0.0.1:5123/"), localShown, page == null ? null : new Uri(page)));

    [Theory]
    [InlineData("http://127.0.0.1:5123/transfers", true)]
    [InlineData("http://127.0.0.1:5123/api/v1/auth/desktop?token=abc", true)]
    [InlineData("http://127.0.0.1:5124/", false)]
    [InlineData("http://localhost:5123/", false)]
    [InlineData("https://127.0.0.1:5123/", false)]
    [InlineData("https://example.test/", false)]
    [InlineData("about:blank", false)]
    public void The_window_keeps_only_the_apps_own_pages(string link, bool own) =>
        Assert.Equal(own, WebWindow.IsOwn(new Uri("http://127.0.0.1:5123/"), new Uri(link)));

    private sealed class FakeHost : IBridgeHost
    {
        public string? Folder { get; set; }

        public List<string> PickerTitles { get; } = [];

        public FakeIntegration Integration { get; } = new();

        IDesktopIntegration? IBridgeHost.Integration => Integration;

        public Task<string?> PickFolderAsync(string title)
        {
            PickerTitles.Add(title);
            return Task.FromResult(Folder);
        }

        public IReadOnlyList<string> Files { get; set; } = [];

        public Task<IReadOnlyList<string>> PickFilesAsync(string title)
        {
            PickerTitles.Add(title);
            return Task.FromResult(Files);
        }
    }

    private sealed class FakeIntegration : IDesktopIntegration
    {
        public bool Refuse { get; set; }

        public bool CanStartWithSystem => true;

        public bool StartsWithSystem { get; private set; }

        public bool CanOpenTorrents => true;

        public bool OpensTorrents { get; private set; }

        public void SetStartsWithSystem(bool start) => StartsWithSystem = Refuse ? throw new UnauthorizedAccessException("Access to the registry key is denied.") : start;

        public void SetOpensTorrents(bool open) => OpensTorrents = Refuse ? throw new UnauthorizedAccessException("Access to the registry key is denied.") : open;
    }
}
