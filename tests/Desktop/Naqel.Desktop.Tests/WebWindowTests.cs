using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using Naqel.Contracts;
using Naqel.Desktop.Connections;
using Naqel.Desktop.Host;

namespace Naqel.Desktop.Tests;

/// <summary>
/// The web UI's window, as far as it can be tested without a web view, which the headless platform doesn't have: its
/// title bar.
/// </summary>
public sealed class WebWindowTests
{
    [Fact]
    public Task Its_title_bar_takes_the_pointer_so_it_drags_the_window() => TestApp.RunAsync(() =>
    {
        var window = new WebWindow();
        window.Show();
        try
        {
            // Hit testing goes by what was drawn
            window.CaptureRenderedFrame()?.Dispose();
            // The empty middle of the title bar is the system's to drag the window by; only what takes the pointer can be
            var hit = window.InputHitTest(new Point(window.Bounds.Width / 2, NaqelWindow.TitleBarHeight / 2)) as Visual;
            var titleBar = hit?.GetSelfAndVisualAncestors().OfType<Grid>().FirstOrDefault(grid => grid.Name == "PART_TitleBar");
            Assert.NotNull(titleBar);
            Assert.Equal("TitleBar", Avalonia.Controls.Chrome.WindowDecorationProperties.GetElementRole(titleBar).ToString());
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public Task It_takes_files_and_folders_by_their_paths_and_links_dropped_anywhere_on_it() => TestApp.RunAsync(() =>
    {
        var folder = Path.Combine(Path.GetTempPath(), "My trip");
        var file = Path.Combine(folder, "a b.txt");
        var window = new WebWindow();
        var dropped = new List<IReadOnlyList<string>>();
        window.Dropped += (_, items) => dropped.Add(items);
        window.Show();
        try
        {
            // Hit testing goes by what was drawn
            window.CaptureRenderedFrame()?.Dispose();
            var files = new DataTransfer();
            files.Add(DataTransferItem.CreateFile(ItemAt.Of<IStorageFile>(file)));
            files.Add(DataTransferItem.CreateFile(ItemAt.Of<IStorageFolder>(folder)));
            Drop(files);
            Assert.Equal([file, folder], dropped.Single());

            var links = new DataTransfer();
            links.Add(DataTransferItem.CreateText("https://example.test/a.iso\r\nsome words\nmagnet:?xt=urn:btih:abc"));
            Drop(links);
            Assert.Equal(["https://example.test/a.iso", "magnet:?xt=urn:btih:abc"], dropped[1]);

            var words = new DataTransfer();
            words.Add(DataTransferItem.CreateText("some words"));
            Drop(words);
            Assert.Equal(2, dropped.Count);
        }
        finally
        {
            window.Close();
        }

        void Drop(IDataTransfer data)
        {
            foreach (var kind in new[] { RawDragEventType.DragEnter, RawDragEventType.DragOver, RawDragEventType.Drop })
            {
                window.DragDrop(new Point(300, 300), kind, data, DragDropEffects.Copy);
            }
        }
    });

    /// <summary>
    /// The window around the page is light or dark as Naqel's settings say, whatever the system is, in the page's
    /// own colours.
    /// </summary>
    [Fact]
    public Task Each_page_talks_only_to_the_bridge_for_it() => TestApp.RunAsync(() =>
    {
        Uri local = new("http://127.0.0.1:5123/"), nas = new("http://nas:8080/");
        var store = new ConnectionStore(Path.Combine(Path.GetTempPath(), "NaqelBridgeTests", Guid.NewGuid().ToString("N")));
        var served = new List<string>();
        var window = new WebWindow
        {
            LocalBridge = new DesktopBridge(null!, (_, _) => Task.CompletedTask),
            ServerBridge = server =>
            {
                served.Add(server.Name);
                return new ServerPageBridge(server, null!, null!, null!, null, (_, _) => Task.CompletedTask);
            }
        };
        var switcher = new ConnectionSwitcher(new ServerConnector(store, null!, () => new Silent()), store, (local, () => local), window);
        window.Switcher = switcher;

        window.ShowPage(local, local, local: true);
        Assert.Same(window.LocalBridge, window.BridgeFor(new Uri(local, "transfers")));
        Assert.Null(window.BridgeFor(new Uri(nas, "transfers")));
        Assert.Null(window.BridgeFor(null));

        // The one before is still there while a server's page is on its way, and has nothing to say any more
        _ = switcher.ShowAsync(new ServerConnection("1", "NAS", nas));
        window.ShowPage(nas, nas, local: false);
        var shown = Assert.IsType<ServerPageBridge>(window.BridgeFor(new Uri(nas, "locations/films")));
        Assert.Null(window.BridgeFor(new Uri(local, "transfers")));
        // Another page of it doesn't get what the one before asked for
        window.ShowPage(nas, nas, local: false);
        Assert.NotSame(shown, window.BridgeFor(nas));
        Assert.Equal(["NAS", "NAS"], served);
    });

    [Fact]
    public Task Its_window_is_light_or_dark_as_the_settings_say_in_the_pages_colours() => TestApp.RunAsync(() =>
    {
        var app = (App)Avalonia.Application.Current!;
        var window = new WebWindow();
        window.Show();
        try
        {
            foreach (var (scheme, page) in new[] { (ColorScheme.Dark, "#0F1414"), (ColorScheme.Light, "#EDF1F0") })
            {
                app.Use(new NaqelSettings { Scheme = scheme });
                Assert.Equal(Color.Parse(page), Assert.IsAssignableFrom<ISolidColorBrush>(window.Background).Color);
            }
        }
        finally
        {
            window.Close();
            app.Use(new NaqelSettings());
            Localization.Localizer.SetLanguage("en");
        }
    });

    /// <summary>A file or folder the system hands over, of which only its path is asked; the headless platform has none.</summary>
    public class ItemAt : System.Reflection.DispatchProxy
    {
        private Uri? _path;

        public static T Of<T>(string path) where T : class
        {
            var item = Create<T, ItemAt>();
            ((ItemAt)(object)item)._path = new Uri(path);
            return item;
        }

        protected override object? Invoke(System.Reflection.MethodInfo? targetMethod, object?[]? args) => targetMethod?.Name == "get_Path" ? _path : null;
    }

    // A server that never answers
    private sealed class Silent : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => new TaskCompletionSource<HttpResponseMessage>().Task;
    }
}
