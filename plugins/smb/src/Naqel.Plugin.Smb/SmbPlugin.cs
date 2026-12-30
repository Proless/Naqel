using System.Globalization;
using Naqel.Plugins;
using Naqel.Smb;

namespace Naqel.Plugin.Smb;

/// <summary>
/// SMB for the Naqel app: a folder in a share on a NAS, a Windows computer or a Samba server as a kind of location,
/// signed in to with a user name and a password, without mounting it.
/// </summary>
public sealed class SmbPlugin : INaqelPlugin
{
    /// <summary>The kind of location, as locations name it.</summary>
    public const string Kind = "smb";

    /// <summary>The setting for the server's name or address.</summary>
    public const string HostSetting = "host";

    /// <summary>The setting for the share's name.</summary>
    public const string ShareSetting = "share";

    /// <summary>The setting for the folder in the share.</summary>
    public const string FolderSetting = "folder";

    /// <summary>The setting for the user name.</summary>
    public const string UserSetting = "user";

    /// <summary>The setting for the password.</summary>
    public const string PasswordSetting = "password";

    /// <summary>The setting for the user's Windows domain.</summary>
    public const string DomainSetting = "domain";

    /// <summary>The setting for the server's port.</summary>
    public const string PortSetting = "port";

    /// <inheritdoc />
    public void Register(IPluginRegistry registry, IPluginContext context)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(context);
        registry.AddStorageKind(new StorageKind(Kind, "SMB",
        [
            new SettingDefinition(HostSetting, "Server", SettingKind.Text)
            {
                Description = "The server's name or address, such as nas.local or 192.168.1.10.",
                Required = true,
                IsAddress = true
            },
            new SettingDefinition(ShareSetting, "Share", SettingKind.Text)
            {
                Description = "The share name only, such as media for \\\\nas\\media.",
                Required = true
            },
            new SettingDefinition(FolderSetting, "Folder", SettingKind.Text)
            {
                Description = "Folder within the share, such as films/new. Leave empty for the entire share."
            },
            new SettingDefinition(UserSetting, "User name", SettingKind.Text) { Required = true },
            new SettingDefinition(PasswordSetting, "Password", SettingKind.Secret) { Required = true },
            new SettingDefinition(DomainSetting, "Domain", SettingKind.Text)
            {
                Description = "The user's Windows domain. Leave empty for local users, such as on a NAS."
            },
            new SettingDefinition(PortSetting, "Port", SettingKind.Number) { Default = "445", IsAddress = true }
        ], Create));
    }

    /// <summary>The storage a location of this kind has, from its settings.</summary>
    /// <exception cref="ArgumentException">A setting can't be one, such as a port that isn't, or one that's needed is empty</exception>
    public static SmbStorage Create(IReadOnlyDictionary<string, string> settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var port = settings.GetValueOrDefault(PortSetting) is { Length: > 0 } text ? text.Trim() : "445";
        if (!int.TryParse(port, NumberStyles.None, CultureInfo.InvariantCulture, out var number) || number is < 1 or > 65535)
        {
            throw new ArgumentException($"{port} isn't a valid port");
        }
        return new SmbStorage(new SmbOptions(Value(HostSetting), Value(ShareSetting), Value(UserSetting), Value(PasswordSetting))
        {
            Port = number,
            Domain = Value(DomainSetting),
            Folder = Value(FolderSetting)
        });

        string Value(string key) => settings.GetValueOrDefault(key) ?? "";
    }
}
