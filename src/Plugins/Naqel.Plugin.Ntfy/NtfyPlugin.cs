using Naqel.Plugin.Notifications;
using Naqel.Plugins;

namespace Naqel.Plugin.Ntfy;

/// <summary>
/// ntfy for the Naqel app: as many topics as the user adds, each getting a notification when a transfer completes or
/// fails, as its settings say, in Naqel's language, and a test notification from a topic's settings. A URL that names
/// no topic is refused before it's kept.
/// </summary>
public sealed class NtfyPlugin : INaqelPlugin
{
    /// <summary>The kind of entry of a topic.</summary>
    public const string Kind = "topic";

    /// <summary>The setting for the topic's URL.</summary>
    public const string UrlSetting = TransferNotification.UrlSetting;

    /// <summary>The setting for an access token.</summary>
    public const string TokenSetting = "token";

    private static readonly HttpClient Client = TransferNotification.NewClient();

    /// <inheritdoc />
    public void Register(IPluginRegistry registry, IPluginContext context)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(context);
        registry.AddEntryKind(new EntryKind(Kind, "ntfy topic",
        [
            new SettingDefinition(UrlSetting, "URL", SettingKind.Text)
            {
                Description = "The topic's URL, such as https://ntfy.sh/my-downloads.",
                Required = true,
                IsAddress = true
            },
            new SettingDefinition(TokenSetting, "Access token", SettingKind.Secret) { Description = "Required only for protected topics." },
            .. TransferNotification.WhenSettings()
        ])
        {
            Description = "Sends a notification to each topic when a transfer completes or fails, depending on its settings."
        }, values => NtfyNotifier.TopicOf(TransferNotification.UrlOf(key => values.GetValueOrDefault(key), context.Localizer), context.Localizer));
        var notifier = new NtfyNotifier(Client, context.Entries, context.Localizer);
        registry.AddObserver(notifier);
        registry.AddAction(new PluginAction(TransferNotification.TestAction, "Send a test notification") { EntryKind = Kind }, notifier.SendTestAsync);
    }
}
