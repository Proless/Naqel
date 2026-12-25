using Naqel.Plugin.Notifications;
using Naqel.Plugins;

namespace Naqel.Plugin.Webhook;

/// <summary>
/// Webhooks for the Naqel app: as many as the user adds, each getting the transfers that complete or fail, as its
/// settings say, as JSON in a POST request to its URL, signed in with a bearer token, basic authentication or a header
/// of the user's choice, and a test notification from a webhook's settings.
/// </summary>
public sealed class WebhookPlugin : INaqelPlugin
{
    /// <summary>The kind of entry of a webhook.</summary>
    public const string Kind = "webhook";

    /// <summary>The setting for the URL.</summary>
    public const string UrlSetting = TransferNotification.UrlSetting;

    /// <summary>The setting for how it signs in: <c>none</c>, <c>bearer</c>, <c>basic</c> or <c>header</c>.</summary>
    public const string AuthenticationSetting = "authentication";

    /// <summary>The setting for the bearer token.</summary>
    public const string TokenSetting = "token";

    /// <summary>The setting for basic authentication's user name.</summary>
    public const string UserSetting = "user";

    /// <summary>The setting for basic authentication's password.</summary>
    public const string PasswordSetting = "password";

    /// <summary>The setting for the custom header's name.</summary>
    public const string HeaderSetting = "header";

    /// <summary>The setting for the custom header's value.</summary>
    public const string HeaderValueSetting = "headerValue";

    private static readonly HttpClient Client = TransferNotification.NewClient();

    /// <inheritdoc />
    public void Register(IPluginRegistry registry, IPluginContext context)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(context);
        registry.AddEntryKind(new EntryKind(Kind, "Webhook",
        [
            new SettingDefinition(UrlSetting, "URL", SettingKind.Text)
            {
                Description = "Where the JSON is sent, in a POST request: an http or https URL.",
                Required = true
            },
            new SettingDefinition(AuthenticationSetting, "Authentication", SettingKind.Choice)
            {
                Default = "none",
                Choices = ["none", "bearer", "basic", "header"],
                ChoiceTitles = new Dictionary<string, string>
                {
                    ["none"] = "None",
                    ["bearer"] = "Bearer token",
                    ["basic"] = "Basic",
                    ["header"] = "Custom header"
                }
            },
            new SettingDefinition(TokenSetting, "Token", SettingKind.Secret)
            {
                Description = "Sent as Authorization: Bearer and the token.",
                Required = true,
                VisibleWhen = new SettingCondition(AuthenticationSetting, ["bearer"])
            },
            new SettingDefinition(UserSetting, "User name", SettingKind.Text)
            {
                Required = true,
                VisibleWhen = new SettingCondition(AuthenticationSetting, ["basic"])
            },
            new SettingDefinition(PasswordSetting, "Password", SettingKind.Secret)
            {
                VisibleWhen = new SettingCondition(AuthenticationSetting, ["basic"])
            },
            new SettingDefinition(HeaderSetting, "Header name", SettingKind.Text)
            {
                Description = "Such as X-Api-Key.",
                Required = true,
                VisibleWhen = new SettingCondition(AuthenticationSetting, ["header"])
            },
            new SettingDefinition(HeaderValueSetting, "Header value", SettingKind.Secret)
            {
                Required = true,
                VisibleWhen = new SettingCondition(AuthenticationSetting, ["header"])
            },
            .. TransferNotification.WhenSettings()
        ])
        {
            Description = "Each webhook gets the transfers that complete or fail, as its settings say, as JSON in a POST request."
        }, values => Check(values, context.Localizer));
        var notifier = new WebhookNotifier(Client, context.Entries, context.Localizer, context.Environment);
        registry.AddObserver(notifier);
        registry.AddAction(new PluginAction(TransferNotification.TestAction, "Send a test notification") { EntryKind = Kind }, notifier.SendTestAsync);
    }

    // A webhook's URL and header, before it's kept, so it isn't one that can never be sent
    private static void Check(IReadOnlyDictionary<string, string> values, IPluginLocalizer localizer)
    {
        var url = values.TryGetValue(UrlSetting, out var value) ? value.Trim() : "";
        if (TransferNotification.HttpUrlOf(url) == null)
        {
            throw new ArgumentException(TransferNotification.NotAUrl(url, localizer));
        }
        if (values.TryGetValue(HeaderSetting, out var header) && !WebhookNotifier.CanSend(header.Trim()))
        {
            throw new ArgumentException(WebhookNotifier.NotAHeader(header.Trim(), localizer));
        }
    }
}
