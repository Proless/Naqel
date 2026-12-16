using Naqel.Plugins;

namespace Naqel.Plugin.Notifications;

/// <summary>
/// Notifications for the Naqel app: when a transfer completes or fails, a message to an ntfy topic, a Gotify server or a
/// webhook, whichever its settings name, in Naqel's language. Changed settings count from the next transfer on.
/// </summary>
public sealed class NotificationsPlugin : INaqelPlugin
{
    /// <summary>The setting for notifying when a transfer completes.</summary>
    public const string CompletedSetting = "completed";

    /// <summary>The setting for notifying when a transfer fails.</summary>
    public const string FailedSetting = "failed";

    /// <summary>The setting for the ntfy topic's URL.</summary>
    public const string NtfyUrlSetting = "ntfyUrl";

    /// <summary>The setting for an ntfy access token.</summary>
    public const string NtfyTokenSetting = "ntfyToken";

    /// <summary>The setting for the Gotify server's URL.</summary>
    public const string GotifyUrlSetting = "gotifyUrl";

    /// <summary>The setting for the Gotify app's token.</summary>
    public const string GotifyTokenSetting = "gotifyToken";

    /// <summary>The setting for the webhook's URL.</summary>
    public const string WebhookUrlSetting = "webhookUrl";

    // One client for every notification, its connections renewed now and then, as a server's address may change
    private static readonly HttpClient Client = new(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) })
    {
        Timeout = TimeSpan.FromSeconds(30)
    };

    /// <inheritdoc />
    public void Register(IPluginRegistry registry, IPluginContext context)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(context);
        registry.AddSettings(
        [
            new SettingDefinition(CompletedSetting, "When a transfer completes", SettingKind.Boolean) { Default = "true" },
            new SettingDefinition(FailedSetting, "When a transfer fails", SettingKind.Boolean) { Default = "true" },
            new SettingDefinition(NtfyUrlSetting, "ntfy topic", SettingKind.Text)
            {
                Description = "The topic's URL, such as https://ntfy.sh/my-downloads. Leave it empty for no ntfy."
            },
            new SettingDefinition(NtfyTokenSetting, "ntfy access token", SettingKind.Secret)
            {
                Description = "Only for a topic that needs one."
            },
            new SettingDefinition(GotifyUrlSetting, "Gotify server", SettingKind.Text)
            {
                Description = "The server's URL, such as https://gotify.example.com. Leave it empty for no Gotify."
            },
            new SettingDefinition(GotifyTokenSetting, "Gotify app token", SettingKind.Secret)
            {
                Description = "The token of an app made for Naqel in Gotify."
            },
            new SettingDefinition(WebhookUrlSetting, "Webhook", SettingKind.Text)
            {
                Description = "A URL that gets each notification as JSON in a POST request. Leave it empty for none."
            }
        ]);
        registry.AddObserver(new Notifier(Client, context.Settings, context.Localizer));
    }
}
