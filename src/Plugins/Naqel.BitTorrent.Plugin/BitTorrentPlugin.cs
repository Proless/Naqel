using System.Globalization;
using Naqel.Plugins;

namespace Naqel.BitTorrent.Plugin;

/// <summary>
/// BitTorrent for the Naqel app (ADR-0023): an engine on MonoTorrent for <c>magnet:</c> links and <c>.torrent</c> files,
/// saving into folder locations, seeding until a ratio, with DHT, port forwarding and local peer discovery, each a
/// setting.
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

    /// <summary>The port other peers connect to, unless the settings say another.</summary>
    public const int DefaultPort = 6881;

    /// <inheritdoc />
    public void Register(IPluginRegistry registry, IPluginContext context)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(context);
        registry.AddSettings(
        [
            new SettingDefinition(SeedRatioSetting, "Seed until ratio", SettingKind.Number)
            {
                Description = "A finished torrent uploads this many times what it downloaded, then completes; 0 completes it at once",
                Default = "1"
            },
            new SettingDefinition(PortSetting, "Port", SettingKind.Number)
            {
                Description = "The port other peers connect to",
                Default = DefaultPort.ToString(CultureInfo.InvariantCulture)
            },
            new SettingDefinition(DhtSetting, "DHT", SettingKind.Boolean)
            {
                Description = "Find peers without a tracker, as most magnet links need",
                Default = "true"
            },
            new SettingDefinition(PortForwardingSetting, "Port forwarding", SettingKind.Boolean)
            {
                Description = "Ask the router, through UPnP or NAT-PMP, to open the port, so other peers can reach this one",
                Default = "true"
            },
            new SettingDefinition(LocalPeerDiscoverySetting, "Local peer discovery", SettingKind.Boolean)
            {
                Description = "Find peers for the same torrent on the local network",
                Default = "true"
            }
        ]);
        registry.AddEngine(new BitTorrentEngine(BitTorrentOptions.From(context.Settings), Path.Combine(context.DataDirectory, "engine")));
    }
}
