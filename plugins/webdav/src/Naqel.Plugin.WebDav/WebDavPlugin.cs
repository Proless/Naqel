using Naqel.Http;
using Naqel.Plugins;
using Naqel.WebDav;

namespace Naqel.Plugin.WebDav;

/// <summary>
/// WebDAV for the Naqel app: a folder on a WebDAV server, such as Nextcloud, ownCloud or a NAS, as a kind of location,
/// signed in to with a user name and password.
/// </summary>
public sealed class WebDavPlugin : INaqelPlugin
{
    /// <summary>The kind of location, as locations name it.</summary>
    public const string Kind = "webdav";

    /// <summary>The setting for the folder's URL.</summary>
    public const string UrlSetting = "url";

    /// <summary>The setting for the user name.</summary>
    public const string UserSetting = "user";

    /// <summary>The setting for the password.</summary>
    public const string PasswordSetting = "password";

    /// <inheritdoc />
    public void Register(IPluginRegistry registry, IPluginContext context)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(context);
        registry.AddStorageKind(new StorageKind(Kind, "WebDAV",
        [
            new SettingDefinition(UrlSetting, "URL", SettingKind.Text)
            {
                Description = "The folder's URL, such as https://cloud.example.com/remote.php/dav/files/user/ for Nextcloud.",
                Required = true,
                IsAddress = true
            },
            new SettingDefinition(UserSetting, "User name", SettingKind.Text),
            new SettingDefinition(PasswordSetting, "Password", SettingKind.Secret)
        ], Create));
    }

    /// <summary>The storage a location of this kind has, from its settings.</summary>
    /// <exception cref="ArgumentException">Its URL isn't an http or https URL</exception>
    public static WebDavStorage Create(IReadOnlyDictionary<string, string> settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var url = settings.GetValueOrDefault(UrlSetting)?.Trim() ?? "";
        if (!Uri.TryCreate(url, UriKind.Absolute, out var root) || root.Scheme is not ("http" or "https"))
        {
            throw new ArgumentException($"'{url}' isn't an http or https URL");
        }
        var user = settings.GetValueOrDefault(UserSetting);
        // Signed in with basic authentication, which every WebDAV server takes; only over https is it kept from others
        var transport = string.IsNullOrEmpty(user)
            ? HttpTransport.Default
            : new HttpTransport(HttpTransport.Default.Client) { ConfigureRequest = HttpTransport.BasicAuthentication(user, settings.GetValueOrDefault(PasswordSetting) ?? "") };
        return new WebDavStorage(root, transport);
    }
}
