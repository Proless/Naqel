using Naqel.Plugins;

namespace Naqel.Plugin.RealDebrid;

/// <summary>What the plugin says when something fails, in Naqel's language.</summary>
internal sealed class Texts(IPluginLocalizer localizer, IAppEnvironment environment)
{
    /// <summary>Every message, by key, in English.</summary>
    public static IReadOnlyDictionary<string, string> English { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["atLeastOne"] = "Simultaneous transfers must be at least 1",
        ["notSignedIn"] = "Not signed in to Real-Debrid. Sign in under Accounts",
        ["signInAgain"] = "The Real-Debrid session is no longer valid. Sign out under Accounts, then sign in again",
        ["signInCanceled"] = "Sign-in to Real-Debrid was canceled",
        ["signInExpired"] = "The code has expired. Sign in again",
        ["premium"] = "{name}: Premium until {date}",
        ["free"] = "{name}: Free account with limited downloads",
        ["needsPremium"] = "This download requires a Real-Debrid Premium account",
        ["locked"] = "The Real-Debrid account is locked or not activated",
        ["address"] = "Real-Debrid blocks this IP address, as it does for servers and VPNs. Turn on remote traffic in the plugin's settings",
        ["addressRemote"] = "Real-Debrid blocks this IP address, even with remote traffic turned on",
        ["gone"] = "The file is no longer available on {host}",
        ["blocked"] = "The file isn't available through Real-Debrid",
        ["unsupported"] = "Real-Debrid doesn't support {host}",
        ["tooBig"] = "The file exceeds Real-Debrid's size limit",
        ["notATorrent"] = "Invalid or unsupported torrent",
        ["torrentActive"] = "The torrent is already active in the Real-Debrid account",
        ["torrentReading"] = "Real-Debrid is retrieving the torrent's metadata",
        ["torrentQueued"] = "Queued on Real-Debrid",
        ["torrentDownloading"] = "Downloading on Real-Debrid: {progress}%",
        ["torrentPreparing"] = "Processing on Real-Debrid",
        ["torrentDead"] = "Real-Debrid can't download the torrent: no seeds",
        ["torrentVirus"] = "Real-Debrid detected a virus in the torrent",
        ["magnetFailed"] = "Real-Debrid couldn't retrieve the magnet link's metadata",
        ["torrentFailed"] = "Real-Debrid couldn't download the torrent",
        ["torrentGone"] = "The torrent no longer exists in the Real-Debrid account",
        ["down"] = "{host} is currently unavailable on Real-Debrid",
        ["limit"] = "The Real-Debrid limit for {host} has been reached",
        ["fairUse"] = "The Real-Debrid fair use limit has been reached",
        ["busy"] = "Too many requests to Real-Debrid",
        ["empty"] = "Real-Debrid found no links",
        ["unknownAction"] = "Unknown action: {action}",
        ["entryGone"] = "The item no longer exists in the Real-Debrid account",
        ["deleted"] = "Deleted from Real-Debrid",
        ["notAllDeleted"] = "Some items couldn't be deleted: {reason}",
        ["refused"] = "Real-Debrid returned an error: {reason}",
        ["unreachable"] = "Couldn't connect to Real-Debrid: {reason}"
    };

    /// <summary>A day as Naqel's language writes it.</summary>
    public string DayOf(DateTimeOffset date) => date.ToString("D", environment.Culture);

    /// <summary>The message <paramref name="key"/> with its arguments.</summary>
    public string Of(string key, params (string Name, object? Value)[] arguments) =>
        localizer.Format(key, English[key], arguments.ToDictionary(argument => argument.Name, argument => argument.Value, StringComparer.Ordinal));
}
