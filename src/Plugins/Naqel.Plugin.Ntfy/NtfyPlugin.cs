using Naqel.Plugin.Notifications;
using Naqel.Plugins;

namespace Naqel.Plugin.Ntfy;

/// <summary>
/// ntfy for the Naqel app: a notification to an ntfy topic when a transfer completes or fails, in Naqel's language, and
/// a test notification from its settings. A topic that isn't one is refused before it's kept.
/// </summary>
public sealed class NtfyPlugin : INaqelPlugin
{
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
        registry.AddSettings(
        [
            new SettingDefinition(UrlSetting, "Topic", SettingKind.Text)
            {
                Description = "The topic's URL, such as https://ntfy.sh/my-downloads. Nothing is sent without one."
            },
            new SettingDefinition(TokenSetting, "Access token", SettingKind.Secret) { Description = "Only for a topic that needs one." },
            .. TransferNotification.WhenSettings()
        ], values => Check(values, context.Localizer));
        var notifier = new NtfyNotifier(Client, context.Settings, context.Localizer);
        registry.AddObserver(notifier);
        registry.AddAction(new PluginAction(TransferNotification.TestAction, "Send a test notification"), notifier.SendTestAsync);
    }

    // The topic's URL, where there's one, before it's kept, so it isn't one nothing can ever be sent to
    private static void Check(IReadOnlyDictionary<string, string> values, IPluginLocalizer localizer)
    {
        if (TransferNotification.UrlOf(key => values.GetValueOrDefault(key), localizer) is { } url)
        {
            NtfyNotifier.TopicOf(url, localizer);
        }
    }
}
