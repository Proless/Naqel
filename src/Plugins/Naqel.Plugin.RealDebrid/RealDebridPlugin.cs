using Naqel.Http;
using Naqel.Plugins;

namespace Naqel.Plugin.RealDebrid;

/// <summary>
/// Real-Debrid for the Naqel app, as a resolver: once the user signed in to it, links to the file hosts it supports, to
/// their folders and to link containers are downloaded through the account, at Real-Debrid's speed and without the hosts'
/// own waits, and torrents where the user has it take them, which it downloads itself first.
/// </summary>
public sealed class RealDebridPlugin : INaqelPlugin
{
    /// <summary>The setting for how many jobs run at once through Real-Debrid.</summary>
    public const string AtOnceSetting = "atOnce";

    /// <summary>The setting for using remote traffic, which Real-Debrid asks of servers and VPNs.</summary>
    public const string RemoteSetting = "remote";

    /// <summary>The setting for the hosts whose links Real-Debrid isn't used for, one per line.</summary>
    public const string ExcludedSetting = "excluded";

    // Real-Debrid answers a link in seconds, but it may ask the file host first
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(90);

    /// <inheritdoc />
    public void Register(IPluginRegistry registry, IPluginContext context) =>
        Register(registry, context, new HttpClient(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) }) { Timeout = Timeout },
            HttpTransport.Default, TimeProvider.System);

    /// <summary>
    /// Registers it with the client it asks Real-Debrid with, what it downloads with, and its clock, as the tests do.
    /// </summary>
    internal static void Register(IPluginRegistry registry, IPluginContext context, HttpClient client, HttpTransport transport, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(context);
        registry.AddSettings(
        [
            new SettingDefinition(AtOnceSetting, "Simultaneous transfers", SettingKind.Number)
            {
                Description = "How many run at once through Real-Debrid. Empty: as Naqel's settings say."
            },
            new SettingDefinition(RemoteSetting, "Remote traffic", SettingKind.Boolean)
            {
                Description = "For Naqel on a server or behind a VPN, whose addresses Real-Debrid refuses otherwise. It counts against your account's remote traffic.",
                Default = "false"
            },
            new SettingDefinition(ExcludedSetting, "Excluded domains", SettingKind.Text)
            {
                Description = "Links to these domains and their subdomains go through Real-Debrid only where you choose it, one per line.",
                Multiline = true
            }
        ], values =>
        {
            if (AtOnceOf(values.GetValueOrDefault(AtOnceSetting)) is < 1)
            {
                throw new ArgumentException(context.Localizer.Format("atLeastOne", "At least one transfer must be allowed to run"));
            }
        });

        var texts = new Texts(context.Localizer, context.Environment);
        var hosters = new Hosters(client, Path.Combine(context.DataDirectory, "hosters.json"), time);
        var api = new RealDebridApi(client, context.Accounts, texts, time);
        registry.AddAccountProvider(new RealDebridAccounts(client, hosters, texts, time));
        var torrents = new Torrents(api, Path.Combine(context.DataDirectory, "torrents.json"), texts, time);
        var resolver = new RealDebridResolver(api, hosters, torrents, transport, context.Accounts, context.Settings.GetValue, texts);
        registry.AddResolver(new TransferResolver(RealDebridApi.Service, "Real-Debrid") { Sources = resolver, HandlesAutomatically = resolver.HandlesAutomatically });
        registry.AddObserver(torrents);
        registry.AddAction(new PluginAction("check", "Check the account") { Description = "Asks Real-Debrid whether it takes the account, and until when it's premium." },
            (_, cancellationToken) => api.DescribeAccountAsync(cancellationToken));
    }

    /// <summary>How many jobs run at once, as the setting says, or <c>null</c> for as Naqel's settings say.</summary>
    internal static int? AtOnceOf(string? value) =>
        int.TryParse(value, System.Globalization.CultureInfo.InvariantCulture, out var atOnce) ? atOnce : null;

    /// <summary>The domains the setting lists, one per line, without what's around them when a link was pasted.</summary>
    internal static IReadOnlyList<string> DomainsOf(string? value) =>
        [.. (value ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(line => Uri.TryCreate(line, UriKind.Absolute, out var link) && link.Host.Length > 0 ? link.Host : line.Trim('/', '.', '*'))
            .Select(domain => domain.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? domain[4..] : domain)
            .Where(domain => domain.Length > 0)];
}
