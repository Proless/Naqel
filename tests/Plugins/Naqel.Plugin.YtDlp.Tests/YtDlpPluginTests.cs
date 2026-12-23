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
        ("noQuery", "Type what to search for"), ("notAVideo", "That isn't a video's link"), ("noSuchButton", "The page has no button {button}")
    ];

    private static readonly (string Key, string English)[] Texts =
    [
        // The quality question's view
        ("questions.quality.title", "Choose a quality"), ("questions.quality.fields.quality.title", "Quality"),
        ("questions.quality.fields.quality.choices.best", "Best"), ("questions.quality.fields.quality.choices.audio", "Audio only"),
        ("questions.quality.actions.download.title", "Download"),
        ("errors.noQuality", "No quality was chosen for the video"), ("errors.missing", "{count} of {total} videos couldn't be downloaded: {reason}"),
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

        Assert.Equal([YtDlpPlugin.ExcludedSetting, YtDlpPlugin.SitesSetting, YtDlpPlugin.QualitySetting, YtDlpPlugin.AutoUpdateSetting], plugin.SettingDefinitions.Select(setting => setting.Key));
        Assert.Equal((string.Join('\n', YtDlpPlugin.DefaultExcluded), null), (plugin.Settings.GetValue(YtDlpPlugin.ExcludedSetting), plugin.Settings.GetValue(YtDlpPlugin.SitesSetting)));
        Assert.Equal(("best", "true"), (plugin.Settings.GetValue(YtDlpPlugin.QualitySetting), plugin.Settings.GetValue(YtDlpPlugin.AutoUpdateSetting)));
        Assert.Equal(VideoQuality.Choices, plugin.SettingDefinitions[2].Choices);
        Assert.Equal(YtDlpPlugin.UpdateAction, Assert.Single(plugin.Actions).Key);
        Assert.Equal(SearchPage.Page, Assert.Single(plugin.Pages));

        var engine = Assert.Single(plugin.Registrations.Engines);
        Assert.Equal((YtDlpEngine.EngineName, "yt-dlp"), (engine.Name, engine.Title));
        Assert.Equal(new EngineCapabilities { Pause = true, JobLimits = true, EngineLimits = true, DeleteData = true, AnyLink = true }, engine.Capabilities);
        // A transfer's own: those whose choices depend on the video have none here
        Assert.Equal(["quality", "videoFormat", "audioFormat", "container", "audioFile", "subtitles", "playlist", "videos"], engine.JobSettings.Select(setting => setting.Key));
        Assert.Equal(["quality", "videoFormat", "audioFormat", "subtitles", "videos"],
            engine.JobSettings.Where(setting => setting.Kind == SettingKind.Choice && setting.Choices.Count == 0).Select(setting => setting.Key));
        // The sites come with it, before yt-dlp is there to say them
        Assert.True(engine.CanHandle(new Uri("https://www.arte.tv/en/videos/088501-000-A/mexico/")));
        Assert.False(engine.CanHandle(new Uri("https://drive.google.com/file/d/0ByeS4oOUV-49Zzh4R1J6R09zazQ/view")));

        Naqel.Manager.Tests.Fakes.PluginTranslationAssert.Complete(plugin, ["ar", "de"], Messages, Texts, ("version", []), ("duration", []), ("videos", []), ("channel", []));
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
