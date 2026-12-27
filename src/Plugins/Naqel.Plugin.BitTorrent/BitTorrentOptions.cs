using System.Globalization;
using Naqel.Plugins;

namespace Naqel.Plugin.BitTorrent;

/// <summary>
/// How the engine runs: the port, its network features, and how long finished torrents seed. Read from the plugin's
/// settings, with its defaults.
/// </summary>
public sealed record BitTorrentOptions
{
    private const long Megabyte = 1024 * 1024;

    /// <summary>How much to upload, as a share of what was downloaded, before a torrent completes; 0 completes it at once.</summary>
    public double SeedRatio { get; init; } = 1;

    /// <summary>The port other peers connect to; 0 lets the system pick one, as tests do.</summary>
    public int Port { get; init; } = BitTorrentPlugin.DefaultPort;

    /// <summary>Whether to find peers through the DHT.</summary>
    public bool Dht { get; init; } = true;

    /// <summary>Whether to ask the router to open the port.</summary>
    public bool PortForwarding { get; init; } = true;

    /// <summary>Whether to find peers on the local network.</summary>
    public bool LocalPeerDiscovery { get; init; } = true;

    /// <summary>
    /// The size of the buffer in the job's work folder that a torrent's pieces go through where files are only written from
    /// their start to their end, as on a WebDAV server and to a link that's uploaded to, in bytes; each such torrent has one.
    /// </summary>
    public long BufferSize { get; init; } = BitTorrentPlugin.DefaultBufferSize * Megabyte;

    /// <summary>How long looking at a magnet link waits for a peer to send what the torrent holds; not a setting.</summary>
    public TimeSpan MetadataTimeout { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// The options the settings give, each setting's default where it isn't set or can't be read.
    /// </summary>
    /// <param name="settings">The plugin's settings</param>
    public static BitTorrentOptions From(IPluginSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var defaults = new BitTorrentOptions();
        return new BitTorrentOptions
        {
            SeedRatio = double.TryParse(settings.GetValue(BitTorrentPlugin.SeedRatioSetting), NumberStyles.Float, CultureInfo.InvariantCulture, out var ratio) && ratio >= 0
                ? ratio
                : defaults.SeedRatio,
            Port = int.TryParse(settings.GetValue(BitTorrentPlugin.PortSetting), NumberStyles.Integer, CultureInfo.InvariantCulture, out var port) && port is >= 0 and <= 65535
                ? port
                : defaults.Port,
            Dht = FlagOf(settings.GetValue(BitTorrentPlugin.DhtSetting), defaults.Dht),
            PortForwarding = FlagOf(settings.GetValue(BitTorrentPlugin.PortForwardingSetting), defaults.PortForwarding),
            LocalPeerDiscovery = FlagOf(settings.GetValue(BitTorrentPlugin.LocalPeerDiscoverySetting), defaults.LocalPeerDiscovery),
            BufferSize = int.TryParse(settings.GetValue(BitTorrentPlugin.BufferSizeSetting), NumberStyles.Integer, CultureInfo.InvariantCulture, out var megabytes) && megabytes > 0
                ? megabytes * Megabyte
                : defaults.BufferSize
        };
    }

    private static bool FlagOf(string? value, bool fallback) => bool.TryParse(value, out var flag) ? flag : fallback;
}
