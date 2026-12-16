using Naqel.Plugin.Notifications;
using Naqel.Plugins;

namespace Naqel.Plugin.Webhook;

/// <summary>
/// A webhook for the Naqel app: each transfer that completes or fails, as JSON in a POST request to a URL.
/// </summary>
public sealed class WebhookPlugin : INaqelPlugin
{
    /// <summary>The setting for the URL.</summary>
    public const string UrlSetting = TransferNotification.UrlSetting;

    private static readonly HttpClient Client = TransferNotification.NewClient();

    /// <inheritdoc />
    public void Register(IPluginRegistry registry, IPluginContext context)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(context);
        registry.AddSettings(
        [
            new SettingDefinition(UrlSetting, "URL", SettingKind.Text)
            {
                Description = "Gets each transfer that completes or fails as JSON in a POST request. Nothing is sent without one."
            },
            .. TransferNotification.WhenSettings()
        ]);
        registry.AddObserver(new WebhookNotifier(Client, context.Settings, context.Localizer));
    }
}
