using Naqel.Plugin.Notifications;
using Naqel.Plugins;

namespace Naqel.Plugin.Ntfy;

/// <summary>
/// ntfy for the Naqel app: a notification to an ntfy topic when a transfer completes or fails, in Naqel's language.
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
        ]);
        registry.AddObserver(new NtfyNotifier(Client, context.Settings, context.Localizer));
    }
}
