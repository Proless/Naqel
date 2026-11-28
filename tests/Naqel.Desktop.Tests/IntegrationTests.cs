using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Text;
using Microsoft.Win32;
using Naqel.Desktop.Integration;

namespace Naqel.Desktop.Tests;

/// <summary>
/// What the desktop app does with the system: one app per data folder that takes links from a second start, starting
/// with the system, opening magnet links and torrent files, and how commands for the system are written. The files go
/// to a temporary home folder and the registry entries under a key of the tests' own, never to the user's.
/// </summary>
public sealed class IntegrationTests : IDisposable
{
    private static readonly Launch Naqel = new(Path.Combine("C:", "Program Files", "Naqel", "Naqel.exe"), ["--data", "/data/my naqel"]);

    private readonly string _temp = Path.Combine(Path.GetTempPath(), "NaqelIntegrationTests", Guid.NewGuid().ToString("N"));
    private readonly string _registry = $@"Software\NaqelTests\{Guid.NewGuid():N}";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        try
        {
            Directory.Delete(_temp, recursive: true);
        }
        catch (DirectoryNotFoundException)
        {
            // Nothing was written
        }
        if (OperatingSystem.IsWindows())
        {
            Registry.CurrentUser.DeleteSubKeyTree(_registry, throwOnMissingSubKey: false);
        }
    }

    private string Folder(string name) => Path.Combine(_temp, name);

    #region One app per data folder

    [Fact]
    public async Task A_second_start_hands_its_links_to_the_first_which_hears_them_also_before_it_listens()
    {
        using var first = SingleInstance.TryStart(Folder("data"));
        Assert.NotNull(first);
        Assert.Null(SingleInstance.TryStart(Folder("data")));

        // Links handed over before the app is ready wait for it
        Assert.True(await SingleInstance.HandOverAsync(Folder("data"), ["https://example.test/a.iso", "magnet:?xt=urn:btih:abc"], TimeSpan.FromSeconds(5)));
        var received = new List<IReadOnlyList<string>>();
        var heard = new SemaphoreSlim(0);
        first.OnLinks(links =>
        {
            lock (received)
            {
                received.Add(links);
            }
            heard.Release();
        });
        Assert.True(await heard.WaitAsync(TimeSpan.FromSeconds(5), Token));

        // A start without links only shows the window
        Assert.True(await SingleInstance.HandOverAsync(Folder("data"), [], TimeSpan.FromSeconds(5)));
        Assert.True(await heard.WaitAsync(TimeSpan.FromSeconds(5), Token));

        lock (received)
        {
            Assert.Equal(["https://example.test/a.iso", "magnet:?xt=urn:btih:abc"], received[0]);
            Assert.Empty(received[1]);
        }
    }

    [Fact]
    public async Task What_isnt_a_message_of_Naqels_is_ignored_and_the_next_one_still_arrives()
    {
        using var first = SingleInstance.TryStart(Folder("data"))!;
        var received = new List<IReadOnlyList<string>>();
        first.OnLinks(links =>
        {
            lock (received)
            {
                received.Add(links);
            }
        });

        await using (var stranger = new NamedPipeClientStream(".", SingleInstance.PipeNameOf(Folder("data")), PipeDirection.Out, PipeOptions.CurrentUserOnly))
        {
            await stranger.ConnectAsync(5_000, Token);
            await stranger.WriteAsync(Encoding.UTF8.GetBytes("GET / HTTP/1.1\nhttps://evil.test/x\n"), Token);
        }
        Assert.True(await SingleInstance.HandOverAsync(Folder("data"), ["https://example.test/b.iso"], TimeSpan.FromSeconds(5)));

        await Eventually(() =>
        {
            lock (received)
            {
                return received.Count == 1;
            }
        });
        lock (received)
        {
            Assert.Equal(["https://example.test/b.iso"], Assert.Single(received));
        }
    }

    [Fact]
    public async Task Each_data_folder_has_an_app_of_its_own_and_one_that_stopped_frees_it()
    {
        using (var first = SingleInstance.TryStart(Folder("one")))
        {
            Assert.NotNull(first);
            using var other = SingleInstance.TryStart(Folder("two"));
            Assert.NotNull(other);
        }

        using var again = SingleInstance.TryStart(Folder("one"));
        Assert.NotNull(again);
        Assert.False(await SingleInstance.HandOverAsync(Folder("nobody"), ["x"], TimeSpan.FromMilliseconds(300)));
    }

    [Fact]
    public void A_data_folder_written_differently_is_the_same_folder()
    {
        var name = SingleInstance.PipeNameOf(Folder("data"));

        Assert.Equal(name, SingleInstance.PipeNameOf(Folder("data") + Path.DirectorySeparatorChar));
        Assert.Equal(name, SingleInstance.PipeNameOf(Path.Combine(_temp, "x", "..", "data")));
        Assert.NotEqual(name, SingleInstance.PipeNameOf(Folder("other")));
        Assert.StartsWith("naqel-", name, StringComparison.Ordinal);
        if (OperatingSystem.IsWindows())
        {
            Assert.Equal(name, SingleInstance.PipeNameOf(Folder("data").ToUpperInvariant()));
        }
    }

    [Fact]
    public void The_command_line_says_where_the_data_is_which_links_to_add_and_whether_to_start_in_the_tray()
    {
        var command = CommandLine.Parse(["https://example.test/a.iso", "--minimized", "--data", Folder("data"), "magnet:?xt=urn:btih:abc"]);

        Assert.Equal(Folder("data"), command.DataDirectory);
        Assert.Equal(["https://example.test/a.iso", "magnet:?xt=urn:btih:abc"], command.Links);
        Assert.True(command.Minimized);
        Assert.Equal(["--data", Folder("data")], command.DataArguments);
        Assert.Empty(CommandLine.Parse([]).DataArguments);
        Assert.False(CommandLine.Parse([]).Minimized);
    }

    #endregion

    #region Commands for the system

    [Fact]
    public void A_windows_command_quotes_the_program_and_its_arguments()
    {
        var command = new Launch(@"C:\Program Files\Naqel\Naqel.exe", ["--data", @"D:\My ""Naqel"""]).WindowsCommand("\"%1\"");

        Assert.Equal(@"""C:\Program Files\Naqel\Naqel.exe"" ""--data"" ""D:\My \""Naqel\"""" ""%1""", command);
    }

    [Fact]
    public void A_desktop_entrys_exec_line_escapes_what_its_specification_reserves()
    {
        var exec = new Launch("/opt/naqel/Naqel", ["--data", @"/home/a b/$x`y""z\w 100%"]).DesktopExec("%u");

        Assert.Equal(@"""/opt/naqel/Naqel"" ""--data"" ""/home/a b/\\$x\\`y\\""z\\\\w 100%%"" %u", exec);
    }

    [Fact]
    public void An_apple_script_string_escapes_quotes_and_backslashes()
    {
        Assert.Equal(@"""say \""hi\"" \\ bye""", SystemNotifier.AppleScriptString(@"say ""hi"" \ bye"));
    }

    [Fact]
    public void A_notifier_whose_command_is_missing_says_so_and_doesnt_try_again()
    {
        var calls = 0;
        var notifier = new CommandNotifier("naqel-no-such-command-" + Guid.NewGuid().ToString("N"), (title, message) =>
        {
            calls++;
            return [title, message];
        });

        Assert.False(notifier.TryShow("Done", "a.iso"));
        Assert.False(notifier.TryShow("Done", "b.iso"));
        Assert.Equal(1, calls);
    }

#if WINDOWS
    [Fact]
    public void A_toasts_text_is_escaped_as_xml()
    {
        var xml = WindowsToastNotifier.ToastXml("Download <complete>", "a & b.iso");

        Assert.Contains("<text>Download &lt;complete&gt;</text><text>a &amp; b.iso</text>", xml, StringComparison.Ordinal);
    }

    // Shows a real toast, so it runs only when asked for: NAQEL_TOAST_SMOKE=1
    [Fact]
    public void A_toast_reaches_windows_under_naqels_app_id()
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable("NAQEL_TOAST_SMOKE") == "1", "Shows a real notification; set NAQEL_TOAST_SMOKE=1 to run it");
        var notifier = WindowsToastNotifier.Create(Path.Combine(AppContext.BaseDirectory, "naqel-icon.png"));
        Assert.NotNull(notifier);
        var history = Windows.UI.Notifications.ToastNotificationManager.History;
        history.Clear(WindowsToastNotifier.AppId);

        Assert.True(notifier.TryShow("Naqel test", "A toast from Naqel's tests"));

        Assert.Single(history.GetHistory(WindowsToastNotifier.AppId));
        history.Clear(WindowsToastNotifier.AppId);
    }
#endif

    #endregion

    #region Starting with the system

    [Fact]
    public void On_linux_an_autostart_entry_starts_naqel_in_the_tray_and_turning_it_off_removes_only_naqels()
    {
        var config = Folder("config");
        var autostart = new LinuxAutostart(Naqel, config);
        Assert.False(autostart.IsOn);

        autostart.Set(true);

        Assert.True(autostart.IsOn);
        var entry = File.ReadAllText(Path.Combine(config, "autostart", "naqel.desktop"));
        Assert.Contains($"Exec={Naqel.DesktopExec("--minimized")}", entry, StringComparison.Ordinal);
        Assert.False(new LinuxAutostart(Naqel with { Arguments = ["--data", "/elsewhere"] }, config).IsOn);

        // Another Naqel's entry, on another data folder, isn't removed by this one
        new LinuxAutostart(Naqel with { Arguments = ["--data", "/elsewhere"] }, config).Set(false);
        Assert.True(autostart.IsOn);
        autostart.Set(false);
        Assert.False(autostart.IsOn);
        Assert.False(File.Exists(Path.Combine(config, "autostart", "naqel.desktop")));
    }

    [Fact]
    public void On_macos_a_launch_agent_starts_naqel_in_the_tray()
    {
        var autostart = new MacAutostart(Naqel with { Arguments = ["--data", "/data/a&b"] }, Folder("home"));

        autostart.Set(true);

        Assert.True(autostart.IsOn);
        var agent = File.ReadAllText(Path.Combine(Folder("home"), "Library", "LaunchAgents", "io.github.proless.naqel.plist"));
        Assert.Contains("<string>/data/a&amp;b</string>", agent, StringComparison.Ordinal);
        Assert.Contains("<string>--minimized</string>", agent, StringComparison.Ordinal);
        Assert.Contains("<key>RunAtLoad</key>", agent, StringComparison.Ordinal);

        // Another Naqel's agent, on another data folder, isn't removed by this one
        new MacAutostart(Naqel with { Arguments = ["--data", "/elsewhere"] }, Folder("home")).Set(false);
        Assert.True(autostart.IsOn);
        autostart.Set(false);
        Assert.False(autostart.IsOn);
    }

    [Fact]
    [SupportedOSPlatform("windows")]
    public void On_windows_a_run_value_starts_naqel_in_the_tray()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "The registry is Windows'");
        var autostart = new WindowsAutostart(Naqel, _registry + @"\Run");
        Assert.False(autostart.IsOn);

        autostart.Set(true);

        Assert.True(autostart.IsOn);
        using (var key = Registry.CurrentUser.OpenSubKey(_registry + @"\Run"))
        {
            Assert.Equal(Naqel.WindowsCommand("--minimized"), key!.GetValue("Naqel"));
        }
        autostart.Set(false);
        Assert.False(autostart.IsOn);
    }

    #endregion

    #region Magnet links and torrent files

    [Fact]
    public void On_linux_naqel_becomes_the_default_for_magnet_links_and_torrents_and_the_rest_of_the_list_stays()
    {
        var config = Folder("config");
        var data = Folder("share");
        Directory.CreateDirectory(config);
        File.WriteAllText(Path.Combine(config, "mimeapps.list"), string.Join('\n',
            "[Added Associations]",
            "x-scheme-handler/magnet=other.desktop;",
            "",
            "[Default Applications]",
            "text/html=firefox.desktop",
            "x-scheme-handler/magnet=transmission.desktop",
            ""));
        var registration = new LinuxTorrentRegistration(Naqel, data, config);
        Assert.False(registration.IsOn);

        registration.Set(true);

        Assert.True(registration.IsOn);
        var entry = File.ReadAllText(Path.Combine(data, "applications", "naqel.desktop"));
        Assert.Contains("MimeType=x-scheme-handler/magnet;application/x-bittorrent;", entry, StringComparison.Ordinal);
        Assert.Contains($"Exec={Naqel.DesktopExec("%u")}", entry, StringComparison.Ordinal);
        var defaults = File.ReadAllLines(Path.Combine(config, "mimeapps.list"));
        Assert.Contains("text/html=firefox.desktop", defaults);
        Assert.Contains("x-scheme-handler/magnet=other.desktop;", defaults);
        Assert.Contains("x-scheme-handler/magnet=naqel.desktop", defaults);
        Assert.Contains("application/x-bittorrent=naqel.desktop", defaults);
        Assert.DoesNotContain("x-scheme-handler/magnet=transmission.desktop", defaults);

        registration.Set(false);

        Assert.False(registration.IsOn);
        Assert.False(File.Exists(Path.Combine(data, "applications", "naqel.desktop")));
        defaults = File.ReadAllLines(Path.Combine(config, "mimeapps.list"));
        Assert.Contains("text/html=firefox.desktop", defaults);
        Assert.Contains("[Added Associations]", defaults);
        Assert.DoesNotContain(defaults, line => line.Contains("naqel.desktop", StringComparison.Ordinal));
    }

    [Fact]
    public void On_linux_registering_without_a_list_makes_one()
    {
        var registration = new LinuxTorrentRegistration(Naqel, Folder("share"), Folder("config"));

        registration.Set(true);

        Assert.Equal(["[Default Applications]", "x-scheme-handler/magnet=naqel.desktop", "application/x-bittorrent=naqel.desktop"],
            File.ReadAllLines(Path.Combine(Folder("config"), "mimeapps.list")));
    }

    [Fact]
    [SupportedOSPlatform("windows")]
    public void On_windows_magnet_links_and_torrents_open_with_naqel_and_another_apps_handler_isnt_removed()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "The registry is Windows'");
        var classes = _registry + @"\Classes";
        var registration = new WindowsTorrentRegistration(Naqel, classes);

        registration.Set(true);

        Assert.True(registration.IsOn);
        using (var command = Registry.CurrentUser.OpenSubKey($@"{classes}\magnet\shell\open\command"))
        {
            Assert.Equal(Naqel.WindowsCommand("\"%1\""), command!.GetValue(null));
        }
        using (var magnet = Registry.CurrentUser.OpenSubKey($@"{classes}\magnet"))
        {
            Assert.Equal("", magnet!.GetValue("URL Protocol"));
        }
        using (var torrent = Registry.CurrentUser.OpenSubKey($@"{classes}\.torrent"))
        {
            Assert.Equal("Naqel.Torrent", torrent!.GetValue(null));
        }

        registration.Set(false);
        Assert.False(registration.IsOn);
        Assert.Null(Registry.CurrentUser.OpenSubKey($@"{classes}\magnet"));
        Assert.Null(Registry.CurrentUser.OpenSubKey($@"{classes}\Naqel.Torrent"));

        // Another app's magnet handler stays when Naqel's registration is turned off
        using (var other = Registry.CurrentUser.CreateSubKey($@"{classes}\magnet\shell\open\command"))
        {
            other.SetValue(null, "\"C:\\Other\\other.exe\" \"%1\"");
        }
        registration.Set(false);
        using (var kept = Registry.CurrentUser.OpenSubKey($@"{classes}\magnet\shell\open\command"))
        {
            Assert.Equal("\"C:\\Other\\other.exe\" \"%1\"", kept!.GetValue(null));
        }
    }

    #endregion

    private static async Task Eventually(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "Timed out");
            await Task.Delay(10, Token);
        }
    }
}
