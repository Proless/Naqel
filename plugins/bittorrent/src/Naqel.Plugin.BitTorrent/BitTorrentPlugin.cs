using System.Diagnostics;
using System.Globalization;
using Naqel.Plugins;

namespace Naqel.Plugin.BitTorrent;

/// <summary>
/// BitTorrent for the Naqel app: an engine on MonoTorrent for <c>magnet:</c> links and <c>.torrent</c> files,
/// saving straight into storages that are written anywhere, and through a buffer into those that take a file only from its
/// start to its end, seeding from there until a ratio, with DHT, port forwarding and local peer discovery, each a setting.
/// </summary>
public sealed class BitTorrentPlugin : INaqelPlugin
{
    /// <summary>The setting for how much to upload, as a share of what was downloaded, before a torrent completes.</summary>
    public const string SeedRatioSetting = "seedRatio";

    /// <summary>The setting for the port other peers connect to.</summary>
    public const string PortSetting = "port";

    /// <summary>The setting for finding peers through the DHT, without a tracker.</summary>
    public const string DhtSetting = "dht";

    /// <summary>The setting for asking the router to open the port, through UPnP or NAT-PMP.</summary>
    public const string PortForwardingSetting = "portForwarding";

    /// <summary>The setting for finding peers on the local network.</summary>
    public const string LocalPeerDiscoverySetting = "localPeerDiscovery";

    /// <summary>The setting for how large a torrent's buffer is, in megabytes, where its files are only written in order.</summary>
    public const string BufferSizeSetting = "bufferSize";

    /// <summary>The group of the settings for seeding.</summary>
    public const string SeedingGroup = "seeding";

    /// <summary>The group of the settings for the network.</summary>
    public const string NetworkGroup = "network";

    /// <summary>The group of the settings for what's kept on Naqel's own disk.</summary>
    public const string StorageGroup = "storage";

    /// <summary>The size of a torrent's buffer in megabytes, unless the settings say another.</summary>
    public const int DefaultBufferSize = 512;

    /// <summary>The port other peers connect to, unless the settings say another.</summary>
    public const int DefaultPort = 6881;

    /// <inheritdoc />
    public void Register(IPluginRegistry registry, IPluginContext context)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(context);
        registry.AddSettingGroup(new SettingGroup(SeedingGroup, "Seeding") { Description = "Upload behavior after a download completes." });
        registry.AddSettingGroup(new SettingGroup(NetworkGroup, "Network") { Description = "Peer discovery and incoming connections." });
        registry.AddSettingGroup(new SettingGroup(StorageGroup, "Storage") { Description = "Disk space for torrents saved to WebDAV locations and upload links." });
        registry.AddSettings(new SettingSet(
        [
            new SettingDefinition(SeedRatioSetting, "Seeding ratio", SettingKind.Number)
            {
                Description = "Seeding stops at this upload ratio. 0 disables seeding.",
                Default = "1",
                Group = SeedingGroup
            },
            new SettingDefinition(PortSetting, "Port", SettingKind.Number)
            {
                Description = "Port for incoming peer connections.",
                Default = DefaultPort.ToString(CultureInfo.InvariantCulture),
                Group = NetworkGroup
            },
            new SettingDefinition(DhtSetting, "DHT", SettingKind.Boolean)
            {
                Description = "Finds peers without a tracker. Required for most magnet links.",
                Default = "true",
                Group = NetworkGroup
            },
            new SettingDefinition(PortForwardingSetting, "Port forwarding", SettingKind.Boolean)
            {
                Description = "Opens the port on the router through UPnP or NAT-PMP.",
                Default = "true",
                Group = NetworkGroup
            },
            new SettingDefinition(LocalPeerDiscoverySetting, "Local peer discovery", SettingKind.Boolean)
            {
                Description = "Finds peers on the local network.",
                Default = "true",
                Group = NetworkGroup
            },
            new SettingDefinition(BufferSizeSetting, "Buffer size (MB)", SettingKind.Number)
            {
                Description = "Maximum disk space per torrent. Files larger than half the buffer are downloaded again if the upload is interrupted.",
                Default = DefaultBufferSize.ToString(CultureInfo.InvariantCulture),
                Group = StorageGroup
            }
        ]));
        var engine = new BitTorrentEngine(BitTorrentOptions.From(context.Settings), Path.Combine(context.DataDirectory, "engine"));
        context.Settings.Changed += changed =>
        {
            _ = ApplyAsync(engine, BitTorrentOptions.From(context.Settings));
        };
        registry.AddEngine(engine);
    }

    private static async Task ApplyAsync(BitTorrentEngine engine, BitTorrentOptions options)
    {
        try
        {
            await engine.ApplyAsync(options).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // They're kept, so they apply when Naqel starts the next time
            Trace.TraceWarning($"BitTorrent's changed settings couldn't be applied while it runs: {ex.Message}");
        }
    }
}
