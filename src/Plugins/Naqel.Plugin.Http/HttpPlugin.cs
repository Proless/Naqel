using Naqel.Http;
using Naqel.Plugins;

namespace Naqel.Plugin.Http;

/// <summary>
/// HTTP and HTTPS for the Naqel app: <c>http:</c> and <c>https:</c> links resolve into downloads, and folder URLs into
/// uploads, as generic protocol resolvers that site plugins come before.
/// </summary>
public sealed class HttpPlugin : INaqelPlugin
{
    /// <summary>
    /// The setting for the User-Agent sent with every request.
    /// </summary>
    public const string UserAgentSetting = "userAgent";

    /// <inheritdoc />
    public void Register(IPluginRegistry registry, IPluginContext context)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(context);
        registry.AddSettings(new SettingSet(
        [
            new SettingDefinition(UserAgentSetting, "User-Agent", SettingKind.Text)
            {
                Description = "Sent with every request.",
                Default = HttpTransport.DefaultUserAgent
            }
        ]));

        var resolver = new HttpResolver(context.Settings);
        registry.AddResolver(new TransferResolver { Sources = resolver, Targets = resolver, Role = ResolverRole.Protocol });
    }
}
