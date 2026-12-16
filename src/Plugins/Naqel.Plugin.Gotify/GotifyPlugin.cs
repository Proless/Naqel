using Naqel.Plugin.Notifications;
using Naqel.Plugins;

namespace Naqel.Plugin.Gotify;

/// <summary>
/// Gotify for the Naqel app: a notification to a Gotify server when a transfer completes or fails, in Naqel's language,
/// and a test notification from its settings. A server's URL that isn't one is refused before it's kept.
/// </summary>
public sealed class GotifyPlugin : INaqelPlugin
{
    /// <summary>The setting for the server's URL.</summary>
    public const string UrlSetting = TransferNotification.UrlSetting;

    /// <summary>The setting for the app's token.</summary>
    public const string TokenSetting = "token";

    private static readonly HttpClient Client = TransferNotification.NewClient();

    /// <inheritdoc />
    public void Register(IPluginRegistry registry, IPluginContext context)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(context);
        registry.AddSettings(
        [
            new SettingDefinition(UrlSetting, "Server", SettingKind.Text)
            {
                Description = "The server's URL, such as https://gotify.example.com. Nothing is sent without one."
            },
            new SettingDefinition(TokenSetting, "App token", SettingKind.Secret) { Description = "The token of an app made for Naqel in Gotify." },
            .. TransferNotification.WhenSettings()
        ], values => _ = TransferNotification.UrlOf(key => values.GetValueOrDefault(key), context.Localizer));
        var notifier = new GotifyNotifier(Client, context.Settings, context.Localizer);
        registry.AddObserver(notifier);
        registry.AddAction(new PluginAction(TransferNotification.TestAction, "Send a test notification"), notifier.SendTestAsync);
    }
}
