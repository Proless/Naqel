using Naqel.Plugin.Notifications;
using Naqel.Plugins;

namespace Naqel.Plugin.Gotify;

/// <summary>
/// Gotify for the Naqel app: as many Gotify servers as the user adds, each getting a notification when a transfer
/// completes or fails, as its settings say, in Naqel's language, with its app token, and a test notification from a
/// server's settings. A server's URL that isn't one is refused before it's kept.
/// </summary>
public sealed class GotifyPlugin : INaqelPlugin
{
    /// <summary>The kind of entry of a Gotify server.</summary>
    public const string Kind = "server";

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
        registry.AddEntryKind(new EntryKind(Kind, "Gotify server",
        [
            new SettingDefinition(UrlSetting, "URL", SettingKind.Text)
            {
                Description = "The server's URL, such as https://gotify.example.com.",
                Required = true,
                IsAddress = true
            },
            new SettingDefinition(TokenSetting, "App token", SettingKind.Secret)
            {
                Description = "The token of an application created for Naqel in Gotify.",
                Required = true
            },
            .. TransferNotification.WhenSettings()
        ])
        {
            Description = "Sends a notification to each server when a transfer completes or fails, depending on its settings."
        }, values => TransferNotification.UrlOf(key => values.GetValueOrDefault(key), context.Localizer));
        var notifier = new GotifyNotifier(Client, context.Entries, context.Localizer);
        registry.AddObserver(notifier);
        registry.AddAction(new PluginAction(TransferNotification.TestAction, "Send a test notification") { EntryKind = Kind }, notifier.SendTestAsync);
    }
}
