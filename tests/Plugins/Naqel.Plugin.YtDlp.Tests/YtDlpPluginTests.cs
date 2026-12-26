using System.Text.Json;
using Naqel.Manager;
using Naqel.Plugins;

namespace Naqel.Plugin.YtDlp.Tests;

/// <summary>
/// The Video plugin loaded from its build output as the host loads it: its settings, its action, its engine, its search
/// page and its translations.
/// </summary>
public sealed class YtDlpPluginTests : IDisposable
{
    private const string Id = "Naqel.Plugin.YtDlp";
    private static readonly string Output = Path.Combine(AppContext.BaseDirectory, "ytdlp-plugin");

    // What it says besides its settings: its messages, and its prompt and error by their keys
    private static readonly (string Key, string English)[] Messages =
    [
        ("notADomain", "“{domain}” isn't a valid domain. Example: youtube.com"), ("updated", "yt-dlp {version} installed"),
        ("noQuery", "Enter a search term"), ("notAVideo", "Invalid video link"), ("unknownAction", "Unknown action: {action}"),
        ("noPreset", "The preset no longer exists"),
        ("notATime", "“{time}” isn't a valid time. Example: 1:30"),
        ("notAPart", "The end time must be after the start time"),
        ("notANumber", "“{number}” isn't a valid number of videos"),
        ("notADay", "“{day}” isn't a valid date. Example: 2026-01-31"),
        ("noneLeft", "No videos match the selection"),
        // yt-dlp's own options
        ("optionsTaken", "The options are valid."),
        ("noOptions", "No valid options."),
        ("leftOut.title", "Ignored:"),
        ("leftOut.runs", "{options}: can run other programs."),
        ("leftOut.files", "{options}: can access other files."),
        ("leftOut.signsIn", "{options}: use Accounts to sign in."),
        ("leftOut.unsafe", "{options}: makes the connection insecure."),
        ("leftOut.own", "{options}: managed by Naqel."),
        ("leftOut.unknown", "{options}: unknown option or missing value."),
        // A preset
        ("notALanguage", "“{language}” isn't a valid language code. Example: en"),
        ("notInAName", "Unknown placeholder in file name: {field}"),
        ("notAPath", "“{name}” isn't a valid file name"),
        ("sameName", "The file name is the same for all videos. Add the title, number or ID."),
        // Signing in to a site
        ("signInCanceled", "Sign-in was canceled"),
        ("signIn", "{reason} Sign in to the site under Accounts, then retry."),
        ("signInAgain", "{reason} The sign-in to the site may have expired. Sign in again under Accounts, then retry."),
        ("noPasswordSignIn", "yt-dlp doesn't support signing in to {site} with a password. Use cookies instead."),
        ("noPassword", "Enter the user name and the password"),
        ("noBrowser", "Choose a browser"),
        ("notInBrowser", "No cookies for {site} found in {browser}. Sign in to the site in that browser first."),
        ("noCookies", "Invalid cookies. Paste an export in cookies.txt or JSON format, or the Cookie header of a request."),
        ("otherCookies", "No cookies for {site} found"),
        ("oldCookies", "The cookies for {site} have expired. Sign in to the site again and export new cookies.")
    ];

    private static readonly (string Key, string English)[] Texts =
    [
        // The quality prompt's view
        ("prompts.quality.title", "Choose a quality"), ("prompts.quality.fields.quality.title", "Quality"),
        ("prompts.quality.fields.quality.choices.best", "Best"), ("prompts.quality.fields.quality.choices.audio", "Audio only"),
        ("prompts.quality.actions.download.title", "Download"),
        ("errors.noQuality", "No video quality selected"), ("errors.missing", "{count} of {total} videos couldn't be downloaded: {reason}"),
        ("errors.signIn", "{reason} Sign in to the site under Accounts, then retry."), ("errors.signInAgain", "{reason} The sign-in to the site may have expired. Sign in again under Accounts, then retry."),
        ("notices.leftOut.title", "Some options are ignored"), ("notices.leftOut.text", "{why}"),
        // The prompt that signs in to a site
        ("prompts.signIn.title", "Sign in to a video site"),
        ("prompts.signIn.text", "Sites may block accounts with heavy download activity. Using a secondary account is recommended. To get cookies, sign in to the site in a private window, export them with a browser extension, then close the window without signing out."),
        ("prompts.signIn.problem.title", "Sign-in failed"),
        ("prompts.signIn.problem.text", "{problem}"),
        ("prompts.signIn.fields.site.title", "Site"),
        ("prompts.signIn.fields.site.description", "The site's domain, such as youtube.com."),
        ("prompts.signIn.fields.method.title", "Sign in with"),
        ("prompts.signIn.fields.method.choices.browser", "Browser on this computer"),
        ("prompts.signIn.fields.method.choices.cookies", "Cookies"),
        ("prompts.signIn.fields.method.choices.password", "User name and password"),
        ("prompts.signIn.fields.browser.title", "Browser"),
        ("prompts.signIn.fields.browser.description", "The browser that is signed in to the site."),
        ("prompts.signIn.fields.cookies.title", "Cookies"),
        ("prompts.signIn.fields.cookies.description", "In cookies.txt or JSON format, or the Cookie header of a request."),
        ("prompts.signIn.fields.user.title", "User name"),
        ("prompts.signIn.fields.password.title", "Password"),
        ("prompts.signIn.actions.help.title", "How to get cookies"),
        ("prompts.signIn.actions.signIn.title", "Sign in"),
        // The search page's view
        ("pages.search.fields.query.title", "Search for"), ("pages.search.actions.search.title", "Search"), ("pages.search.actions.download.title", "Download"),
        ("texts.searchFirst", "Searches YouTube with yt-dlp. Thumbnails are loaded by Naqel. Select Download to add a video to a new transfer."),
        ("tables.results.title", "Results"), ("tables.results.empty", "No videos found."), ("tables.results.columns.title.title", "Video"),
        ("tables.results.columns.channel.title", "Channel"), ("tables.results.columns.duration.title", "Duration"), ("tables.results.columns.views.title", "Views")
    ];

    private readonly string _temp = Path.Combine(Path.GetTempPath(), "NaqelYtDlpPluginTests", Guid.NewGuid().ToString("N"));

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        try
        {
            Directory.Delete(_temp, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DirectoryNotFoundException)
        {
            // A loaded plugin's assembly stays open until the process ends
        }
    }

    [Fact]
    public void Its_manifest_is_built_for_these_plugin_contracts_and_it_brings_what_it_uses()
    {
        var manifest = JsonSerializer.Deserialize<PluginManifest>(File.ReadAllText(Path.Combine(Output, PluginManifest.FileName)), new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;

        Assert.Equal(PluginContract.Version.ToString(3), manifest.AbstractionsVersion);
        Assert.Equal((Id, "yt-dlp"), (manifest.Id, manifest.Name));
        Assert.True(File.Exists(Path.Combine(Output, "SharpCompress.dll")));
        Assert.True(File.Exists(Path.Combine(Output, "Naqel.Core.dll")));
    }

    [Fact]
    public async Task It_loads_from_its_folder_with_its_engine_settings_action_and_page_and_says_all_of_it_in_arabic_and_german()
    {
        var plugin = await LoadAsync();

        string[] videos = ["quality", "codec", "container", "audioFile", "audioLanguage", "subtitles", "name", "sdr", "cover", "details", "chapters", "split", "segments", "segmentKinds", "beside", "options"];
        Assert.Equal([YtDlpPlugin.ExcludedSetting, YtDlpPlugin.SitesSetting, YtDlpPlugin.AutoUpdateSetting, YtDlpPlugin.EasySetting, .. videos], plugin.SettingDefinitions.Select(setting => setting.Key));
        Assert.Equal(videos, plugin.SettingDefinitions.Where(setting => setting.Group == Preset.SettingsGroup).Select(setting => setting.Key));
        Assert.Equal(Preset.SettingsGroup, Assert.Single(plugin.SettingGroups).Key);
        // The same in a preset, which can also be for every transfer
        Assert.Equal([.. videos, "default"], Preset.Kind.Settings.Select(setting => setting.Key));
        Assert.Equal((string.Join('\n', YtDlpPlugin.DefaultExcluded), null), (plugin.Settings.GetValue(YtDlpPlugin.ExcludedSetting), plugin.Settings.GetValue(YtDlpPlugin.SitesSetting)));
        Assert.Equal(("best", "true"), (plugin.Settings.GetValue(YtDlpPlugin.QualitySetting), plugin.Settings.GetValue(YtDlpPlugin.AutoUpdateSetting)));
        Assert.Equal(VideoQuality.Choices, plugin.SettingDefinitions.Single(setting => setting.Key == YtDlpPlugin.QualitySetting).Choices);
        Assert.Equal([(YtDlpPlugin.UpdateAction, null, null), (YtDlpPlugin.TryOptionsAction, Preset.SettingsGroup, null), (YtDlpPlugin.TryOptionsAction, null, Preset.KindName)], plugin.Actions.Select(action => (action.Key, action.Group, action.EntryKind)));
        Assert.Equal(SearchPage.Page, Assert.Single(plugin.Pages));
        Assert.Equal((Preset.KindName, "Preset"), (Assert.Single(plugin.EntryKinds).Kind, plugin.EntryKinds[0].Title));
        Assert.Equal((SiteSignIns.ServiceName, "Video sites (yt-dlp)"), (Assert.Single(plugin.Registrations.AccountProviders).Service, plugin.Registrations.AccountProviders[0].Title));

        var engine = Assert.Single(plugin.Registrations.Engines);
        Assert.Equal((YtDlpEngine.EngineName, "yt-dlp"), (engine.Name, engine.Title));
        Assert.Equal(new EngineCapabilities { Pause = true, JobLimits = true, EngineLimits = true, DeleteData = true, AcceptsAnyLink = true }, engine.Capabilities);
        // A transfer's own: those whose choices depend on the video have none here
        Assert.Equal(["preset", "quality", "videoFormat", "audioFormat", "container", "audioFile", "subtitles", "playlist", "videos", "from", "to",
            "tabs", "first", "leaveOut", "since", "languages", "codec", "audioLanguage", "name", "sdr", "cover", "details", "chapters", "split", "segments", "segmentKinds", "beside", "options"], engine.JobSettings.Select(setting => setting.Key));
        Assert.Equal(["quality", "videoFormat", "audioFormat", "subtitles", "videos", "audioLanguage"],
            engine.JobSettings.Where(setting => setting.Kind == SettingKind.Choice && setting.Choices.Count == 0).Select(setting => setting.Key));
        // The sites come with it, before yt-dlp is there to say them
        Assert.True(engine.CanHandle(new Uri("https://www.arte.tv/en/videos/088501-000-A/mexico/")));
        Assert.False(engine.CanHandle(new Uri("https://drive.google.com/file/d/0ByeS4oOUV-49Zzh4R1J6R09zazQ/view")));

        Naqel.Manager.Tests.Fakes.PluginTranslationAssert.Complete(plugin, ["ar", "de"], Messages, Texts, ("version", []), ("duration", []), ("videos", []), ("channel", []), ("leftOut", []));
    }

    [Fact]
    public async Task Its_domains_are_refused_unless_each_is_one()
    {
        var plugin = await LoadAsync();

        plugin.CheckSettings(new Dictionary<string, string> { [YtDlpPlugin.SitesSetting] = "youtube.com\nhttps://www.videos.test/\nexample.co.uk" });
        var refused = Assert.Throws<ArgumentException>(() => plugin.CheckSettings(new Dictionary<string, string> { [YtDlpPlugin.SitesSetting] = "youtube.com\nnot*a*domain" }));
        Assert.Equal("“not*a*domain” isn't a valid domain. Example: youtube.com", refused.Message);
        Assert.Throws<ArgumentException>(() => plugin.CheckSettings(new Dictionary<string, string> { [YtDlpPlugin.ExcludedSetting] = "not*a*domain" }));
    }

    private async Task<LoadedPlugin> LoadAsync()
    {
        var directory = Path.Combine(_temp, "plugins", "ytdlp");
        foreach (var file in Directory.GetFiles(Output, "*", SearchOption.AllDirectories))
        {
            var to = Path.Combine(directory, Path.GetRelativePath(Output, file));
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(file, to);
        }
        var set = await new PluginHost(new PluginHostOptions { PluginsDirectory = Path.Combine(_temp, "plugins"), DataDirectory = Path.Combine(_temp, "data") }).LoadAsync(Token);
        Assert.Empty(set.Failures);
        return Assert.Single(set.Plugins, plugin => plugin.Manifest.Id == Id);
    }
}
