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

    // What it says besides its settings: its messages, and its question and error by their keys
    private static readonly (string Key, string English)[] Messages =
    [
        ("notADomain", "{domain} isn't a domain, such as youtube.com"), ("updated", "yt-dlp {version} is ready"),
        ("noQuery", "Type what to search for"), ("notAVideo", "That isn't a video's link"), ("noSuchButton", "The page has no button {button}"),
        ("noPreset", "The preset it was added with is gone"),
        ("notATime", "{time} isn't a time in the video, such as 1:30"),
        ("notAPart", "The part to download ends before it starts"),
        ("notANumber", "{number} isn't a number of videos"),
        ("notADay", "{day} isn't a day, such as 2026-01-31"),
        ("noneLeft", "No video is left of those chosen"),
        // yt-dlp's own options
        ("optionsTaken", "yt-dlp takes these options."),
        ("noOptions", "There are no options for yt-dlp."),
        ("leftOut.title", "Left out:"),
        ("leftOut.runs", "{options}: can run other programs."),
        ("leftOut.files", "{options}: reaches other files."),
        ("leftOut.signsIn", "{options}: signs in, for which there is Accounts."),
        ("leftOut.unsafe", "{options}: would let others read what is sent."),
        ("leftOut.own", "{options}: Naqel does this itself."),
        ("leftOut.unknown", "{options}: not an option Naqel knows, or without its value."),
        // A preset
        ("notALanguage", "{language} isn't a language's code, such as en"),
        ("notInAName", "A file name can't have {field}"),
        ("notAPath", "{name} isn't a name in the folder it's saved in"),
        ("sameName", "Every video would have the same name: add its title, number or id"),
        // Signing in to a site
        ("signInCanceled", "Signing in was canceled"),
        ("signIn", "{reason} Sign in to the site under Accounts, then retry."),
        ("signInAgain", "{reason} The sign-in to the site may have ended: sign in to it again under Accounts, then retry."),
        ("noPasswordSignIn", "yt-dlp can't sign in to {site} with a password. Use its cookies instead."),
        ("noPassword", "Enter the user name and the password"),
        ("noBrowser", "Choose a browser"),
        ("notInBrowser", "{browser} has no cookies for {site}. Sign in to the site there first."),
        ("noCookies", "Those aren't cookies. Paste what an extension exported as cookies.txt or JSON, or the Cookie header of a request."),
        ("otherCookies", "None of these cookies are for {site}"),
        ("oldCookies", "These cookies for {site} have expired. Sign in to the site again, and export them anew.")
    ];

    private static readonly (string Key, string English)[] Texts =
    [
        // The quality question's view
        ("questions.quality.title", "Choose a quality"), ("questions.quality.fields.quality.title", "Quality"),
        ("questions.quality.fields.quality.choices.best", "Best"), ("questions.quality.fields.quality.choices.audio", "Audio only"),
        ("questions.quality.actions.download.title", "Download"),
        ("errors.noQuality", "No quality was chosen for the video"), ("errors.missing", "{count} of {total} videos couldn't be downloaded: {reason}"),
        ("errors.signIn", "{reason} Sign in to the site under Accounts, then retry."), ("errors.signInAgain", "{reason} The sign-in to the site may have ended: sign in to it again under Accounts, then retry."),
        ("notices.leftOut.title", "Some options are left out"), ("notices.leftOut.text", "{why}"),
        // The question that signs in to a site
        ("questions.signIn.title", "Sign in to a video site"),
        ("questions.signIn.text", "A site can block an account that downloads a lot, so use one you could do without. For cookies, sign in to the site in a private window, export them there with an extension, and close the window without signing out."),
        ("questions.signIn.problem.title", "Not signed in yet"),
        ("questions.signIn.problem.text", "{problem}"),
        ("questions.signIn.fields.site.title", "Site"),
        ("questions.signIn.fields.site.description", "Its domain, such as youtube.com."),
        ("questions.signIn.fields.method.title", "Sign in with"),
        ("questions.signIn.fields.method.choices.browser", "A browser on this computer"),
        ("questions.signIn.fields.method.choices.cookies", "Cookies"),
        ("questions.signIn.fields.method.choices.password", "User name and password"),
        ("questions.signIn.fields.browser.title", "Browser"),
        ("questions.signIn.fields.browser.description", "Where you're signed in to the site."),
        ("questions.signIn.fields.cookies.title", "Cookies"),
        ("questions.signIn.fields.cookies.description", "As cookies.txt or JSON, or the Cookie header of a request."),
        ("questions.signIn.fields.user.title", "User name"),
        ("questions.signIn.fields.password.title", "Password"),
        ("questions.signIn.actions.help.title", "How to get cookies"),
        ("questions.signIn.actions.signIn.title", "Sign in"),
        // The search page's view
        ("pages.search.fields.query.title", "Search for"), ("pages.search.actions.search.title", "Search"), ("pages.search.actions.download.title", "Download"),
        ("texts.searchFirst", "yt-dlp searches YouTube, and Naqel gets the pictures of the videos it finds. Download hands a video to New."),
        ("tables.results.title", "Videos found"), ("tables.results.empty", "No video was found."), ("tables.results.columns.title.title", "Video"),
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
        Assert.Equal(new EngineCapabilities { Pause = true, JobLimits = true, EngineLimits = true, DeleteData = true, AnyLink = true }, engine.Capabilities);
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
        Assert.Equal("not*a*domain isn't a domain, such as youtube.com", refused.Message);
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
