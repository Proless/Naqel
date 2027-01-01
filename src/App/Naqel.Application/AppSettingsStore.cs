using System.Globalization;
using System.Text.Json;
using Naqel.Contracts;
using Naqel.Manager;
using Naqel.Plugins;

namespace Naqel.Application;

/// <summary>
/// What Naqel keeps for itself: the user's settings (<see cref="NaqelSettings"/>), as they are now and in the store, the
/// plugins turned off, and what it has done once already.
/// </summary>
/// <param name="store">Where it's kept</param>
/// <param name="defaultSources">The plugin sources until the user changes them</param>
internal sealed class AppSettingsStore(ISettingsStore store, IReadOnlyList<PluginSource> defaultSources)
{
    private const string Scope = "naqel";
    private const string DisabledPlugins = "disabledPlugins";
    private const string NamedPlugins = "namedPlugins";
    private const string IncludedPlugins = "includedPlugins";
    private const string PluginPublishers = "pluginPublishers";
    private const string DefaultLocationMade = "defaultLocationMade";
    private const string Instance = "instance";
    private const string WorkFolders = "workFolders";

    // Each setting by its key: how it's kept, and what's read back, which leaves the default for what isn't one
    private static readonly Field[] Fields =
    [
        new("maxActiveTransfers", settings => Text(settings.MaxActiveTransfers),
            (settings, text) => TryNumber(text, out var number) && number is > 0 and <= int.MaxValue ? settings with { MaxActiveTransfers = (int)number } : settings),
        new("maxActiveTransfersPerHost", settings => Text(settings.MaxActiveTransfersPerHost),
            (settings, text) => TryNumber(text, out var number) && number is >= 0 and <= int.MaxValue ? settings with { MaxActiveTransfersPerHost = (int)number } : settings),
        new("connectionsPerTransfer", settings => Text(settings.ConnectionsPerTransfer),
            (settings, text) => TryNumber(text, out var number) && number is > 0 and <= int.MaxValue ? settings with { ConnectionsPerTransfer = (int)number } : settings),
        new("maxBytesPerSecond", settings => Text(settings.MaxBytesPerSecond),
            (settings, text) => TryNumber(text, out var number) && number >= 0 ? settings with { MaxBytesPerSecond = number } : settings),
        new("startFollowUps", settings => settings.StartFollowUps ? "true" : "false",
            (settings, text) => bool.TryParse(text, out var start) ? settings with { StartFollowUps = start } : settings),
        new("checkSavedFiles", settings => settings.CheckSavedFiles ? "true" : "false",
            (settings, text) => bool.TryParse(text, out var check) ? settings with { CheckSavedFiles = check } : settings),
        new("defaultDestination", settings => settings.DefaultDestination?.OriginalString,
            (settings, text) => Uri.TryCreate(text, UriKind.Absolute, out var destination) ? settings with { DefaultDestination = destination } : settings,
            settings => HasPassword(settings.DefaultDestination)),
        new("rules", settings => Json(settings.Rules),
            (settings, text) => ReadList<DestinationRule>(text) is { } rules ? settings with { Rules = rules } : settings,
            settings => settings.Rules.Any(rule => HasPassword(rule.Destination))),
        new("resolverOrder", settings => Json(settings.ResolverOrder),
            (settings, text) => ReadList<string>(text) is { } order ? settings with { ResolverOrder = order } : settings),
        new("writeMode", settings => settings.WriteMode.ToString(),
            (settings, text) => TryEnum<TransferWriteMode>(text, out var mode) ? settings with { WriteMode = mode } : settings),
        new("workFolder", settings => settings.WorkFolder,
            (settings, text) => Path.IsPathFullyQualified(text) ? settings with { WorkFolder = text } : settings),
        new("workFolderLimit", settings => settings.WorkFolderLimit is { } limit ? Text(limit) : null,
            (settings, text) => TryNumber(text, out var number) && number >= 0 ? settings with { WorkFolderLimit = number } : settings),
        new("workFolderUse", settings => settings.WorkFolderUse?.ToString(),
            (settings, text) => TryEnum<WorkFolderUse>(text, out var use) ? settings with { WorkFolderUse = use } : settings),
        new("userAgent", settings => settings.UserAgent,
            (settings, text) => AppHttp.IsUserAgent(text) ? settings with { UserAgent = text } : settings),
        new("pluginSources", settings => Json(settings.PluginSources),
            (settings, text) => ReadList<PluginSource>(text) is { } sources ? settings with { PluginSources = sources } : settings,
            settings => settings.PluginSources.Any(source => Uri.TryCreate(source.Address, UriKind.Absolute, out var address) && HasPassword(address))),
        new("pluginsOffered", settings => settings.PluginsOffered ? "true" : "false",
            (settings, text) => bool.TryParse(text, out var offered) ? settings with { PluginsOffered = offered } : settings),
        new("scheme", settings => settings.Scheme.ToString(),
            (settings, text) => TryEnum<ColorScheme>(text, out var scheme) ? settings with { Scheme = scheme } : settings),
        new("language", settings => settings.Language,
            (settings, text) => SettingsOperations.IsLanguageTag(text) ? settings with { Language = text } : settings)
    ];

    private volatile NaqelSettings _current = new() { PluginSources = defaultSources };

    /// <summary>The user's settings as they are now, from any thread.</summary>
    public NaqelSettings Current => _current;

    /// <summary>Reads the user's settings, as Naqel starts.</summary>
    public async Task LoadAsync(CancellationToken cancellationToken)
    {
        var values = await store.GetAllAsync(Scope, cancellationToken).ConfigureAwait(false);
        _current = Fields.Aggregate(new NaqelSettings { PluginSources = defaultSources }, (settings, field) => values.TryGetValue(field.Key, out var text) ? field.Read(settings, text) : settings);
    }

    /// <summary>Keeps the user's settings, all or none, so what's saved is always what the user once chose.</summary>
    public async Task SaveAsync(NaqelSettings settings, CancellationToken cancellationToken)
    {
        await store.SetAsync(Scope, [.. Fields.Select(field => new SettingChange(field.Key, field.Write(settings), field.IsSecret?.Invoke(settings) ?? false))], cancellationToken).ConfigureAwait(false);
        _current = settings;
    }

    /// <summary>The ids of the plugins the user turned off.</summary>
    public async Task<IReadOnlyList<string>> LoadDisabledPluginsAsync(CancellationToken cancellationToken) =>
        await ReadAsync<List<string>>(DisabledPlugins, cancellationToken).ConfigureAwait(false) ?? [];

    public Task SaveDisabledPluginsAsync(IEnumerable<string> ids, CancellationToken cancellationToken) =>
        WriteAsync(DisabledPlugins, ids.Order(StringComparer.Ordinal).ToList(), cancellationToken);

    /// <summary>The ids of the plugins the host names that have been installed since they're named.</summary>
    public async Task<IReadOnlySet<string>> LoadNamedPluginsAsync(CancellationToken cancellationToken) =>
        await ReadAsync<HashSet<string>>(NamedPlugins, cancellationToken).ConfigureAwait(false) ?? [];

    public Task SaveNamedPluginsAsync(IReadOnlyList<string> ids, CancellationToken cancellationToken) => WriteAsync(NamedPlugins, ids, cancellationToken);

    /// <summary>The ids of the plugins that came with the app and have been installed.</summary>
    public async Task<IReadOnlySet<string>> LoadIncludedPluginsAsync(CancellationToken cancellationToken) =>
        await ReadAsync<HashSet<string>>(IncludedPlugins, cancellationToken).ConfigureAwait(false) ?? [];

    public Task SaveIncludedPluginsAsync(IEnumerable<string> ids, CancellationToken cancellationToken) =>
        WriteAsync(IncludedPlugins, ids.Order(StringComparer.Ordinal).ToList(), cancellationToken);

    /// <summary>Who the user has installed plugins from, as the catalog names them.</summary>
    public async Task<IReadOnlySet<string>> LoadPluginPublishersAsync(CancellationToken cancellationToken) =>
        await ReadAsync<HashSet<string>>(PluginPublishers, cancellationToken).ConfigureAwait(false) ?? [];

    public Task SavePluginPublishersAsync(IReadOnlySet<string> publishers, CancellationToken cancellationToken) => WriteAsync(PluginPublishers, publishers, cancellationToken);

    /// <summary>Whether Naqel has made its first location, which it does only once.</summary>
    public Task<bool> IsDefaultLocationMadeAsync(CancellationToken cancellationToken) => ReadAsync<bool>(DefaultLocationMade, cancellationToken);

    public Task SetDefaultLocationMadeAsync(CancellationToken cancellationToken) => WriteAsync(DefaultLocationMade, true, cancellationToken);

    /// <summary>An id of this Naqel's own, made as it first starts, by which it knows what's its own where several share a folder.</summary>
    public async Task<string> LoadInstanceAsync(CancellationToken cancellationToken)
    {
        if (await ReadAsync<string>(Instance, cancellationToken).ConfigureAwait(false) is { Length: > 0 } instance)
        {
            return instance;
        }
        var made = Guid.NewGuid().ToString("N");
        await WriteAsync(Instance, made, cancellationToken).ConfigureAwait(false);
        return made;
    }

    /// <summary>The folders transfers may have content in that they worked in.</summary>
    public async Task<IReadOnlyList<string>> LoadWorkFoldersAsync(CancellationToken cancellationToken) =>
        await ReadAsync<List<string>>(WorkFolders, cancellationToken).ConfigureAwait(false) ?? [];

    public Task SaveWorkFoldersAsync(IReadOnlyList<string> folders, CancellationToken cancellationToken) => WriteAsync(WorkFolders, folders, cancellationToken);

    private async Task<T?> ReadAsync<T>(string key, CancellationToken cancellationToken) =>
        (await store.GetAllAsync(Scope, cancellationToken).ConfigureAwait(false)).TryGetValue(key, out var text) ? JsonSerializer.Deserialize<T>(text) : default;

    private Task WriteAsync<T>(string key, T value, CancellationToken cancellationToken) =>
        store.SetAsync(Scope, [new(key, JsonSerializer.Serialize(value))], cancellationToken);

    private static string Text(long number) => number.ToString(CultureInfo.InvariantCulture);

    private static bool TryNumber(string text, out long number) => long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out number);

    private static bool TryEnum<T>(string text, out T value) where T : struct, Enum => Enum.TryParse(text, out value) && Enum.IsDefined(value);

    private static string Json<T>(IReadOnlyList<T> list) => JsonSerializer.Serialize(list, NaqelJson.Options);

    // A list as it was kept; null for what can't be read, such as one kept before its items had names
    private static List<T>? ReadList<T>(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<List<T>>(json, NaqelJson.Options);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // Whether a link says how to sign in, such as https://me:secret@example.com/
    private static bool HasPassword(Uri? link) => link is { IsAbsoluteUri: true, UserInfo.Length: > 0 };

    // One that's secret, as with a link's password in it, is kept encrypted, and only then, as what's encrypted is lost with the keys
    private sealed record Field(string Key, Func<NaqelSettings, string?> Write, Func<NaqelSettings, string, NaqelSettings> Read, Func<NaqelSettings, bool>? IsSecret = null);
}
