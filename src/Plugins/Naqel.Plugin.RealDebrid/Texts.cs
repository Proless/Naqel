using Naqel.Plugins;

namespace Naqel.Plugin.RealDebrid;

/// <summary>What the plugin says when something fails, in Naqel's language.</summary>
internal sealed class Texts(IPluginLocalizer localizer, IAppEnvironment environment)
{
    /// <summary>Every message, by key, in English.</summary>
    public static IReadOnlyDictionary<string, string> English { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["atLeastOne"] = "At least one transfer must be allowed to run",
        ["notSignedIn"] = "Sign in to Real-Debrid in Accounts first",
        ["signInAgain"] = "Real-Debrid no longer accepts the account. Sign out of it in Accounts, then sign in again",
        ["signInCanceled"] = "Signing in to Real-Debrid was canceled",
        ["signInExpired"] = "The code expired before it was entered. Sign in again",
        ["premium"] = "{name} is premium until {date}",
        ["free"] = "{name} isn't premium, so Real-Debrid downloads only little for it",
        ["needsPremium"] = "Real-Debrid downloads this only for premium accounts",
        ["locked"] = "Real-Debrid locked the account or hasn't activated it",
        ["address"] = "Real-Debrid refuses this computer's address, as it does for servers and VPNs. Turn on remote traffic in the plugin's settings",
        ["addressRemote"] = "Real-Debrid refuses this computer's address, even with remote traffic",
        ["gone"] = "The file isn't available at {host} anymore",
        ["blocked"] = "Real-Debrid doesn't offer this file",
        ["unsupported"] = "Real-Debrid doesn't support {host}",
        ["tooBig"] = "This is larger than Real-Debrid takes",
        ["notATorrent"] = "This isn't a torrent Real-Debrid can read",
        ["torrentActive"] = "Real-Debrid is downloading this torrent for you already",
        ["torrentReading"] = "Real-Debrid is still finding out what the torrent holds",
        ["torrentQueued"] = "The torrent waits for its turn at Real-Debrid",
        ["torrentDownloading"] = "Real-Debrid is downloading the torrent: {progress}%",
        ["torrentPreparing"] = "Real-Debrid is preparing the torrent's files",
        ["torrentDead"] = "Nobody shares this torrent anymore, so Real-Debrid can't download it",
        ["torrentVirus"] = "Real-Debrid found a virus in the torrent",
        ["magnetFailed"] = "Real-Debrid couldn't find out what the magnet link holds",
        ["torrentFailed"] = "Real-Debrid couldn't download the torrent",
        ["down"] = "Real-Debrid can't reach {host} now",
        ["limit"] = "The limit Real-Debrid has for {host} is used up",
        ["fairUse"] = "Real-Debrid's fair use limit is used up",
        ["busy"] = "Real-Debrid was asked for too much at once",
        ["empty"] = "Real-Debrid found no links in this",
        ["refused"] = "Real-Debrid refused: {reason}",
        ["unreachable"] = "Real-Debrid can't be reached: {reason}"
    };

    /// <summary>A day as Naqel's language writes it.</summary>
    public string DayOf(DateTimeOffset date) => date.ToString("D", environment.Culture);

    /// <summary>The message <paramref name="key"/> with its arguments.</summary>
    public string Of(string key, params (string Name, object? Value)[] arguments) =>
        localizer.Format(key, English[key], arguments.ToDictionary(argument => argument.Name, argument => argument.Value, StringComparer.Ordinal));
}
