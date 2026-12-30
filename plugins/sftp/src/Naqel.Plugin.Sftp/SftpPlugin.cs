using System.Globalization;
using Naqel.Plugins;
using Naqel.Sftp;

namespace Naqel.Plugin.Sftp;

/// <summary>
/// SFTP for the Naqel app: a folder on an SSH server, such as a NAS, a VPS or any Linux machine, as a kind of location,
/// signed in to with a password or a private key, the server's host key checked against the one kept.
/// </summary>
public sealed class SftpPlugin : INaqelPlugin
{
    /// <summary>The kind of location, as locations name it.</summary>
    public const string Kind = "sftp";

    /// <summary>The setting for the server's name or address.</summary>
    public const string HostSetting = "host";

    /// <summary>The setting for the server's port.</summary>
    public const string PortSetting = "port";

    /// <summary>The setting for the user name.</summary>
    public const string UserSetting = "user";

    /// <summary>The setting for the password.</summary>
    public const string PasswordSetting = "password";

    /// <summary>The setting for the private key's text.</summary>
    public const string KeySetting = "privateKey";

    /// <summary>The setting for the private key's passphrase.</summary>
    public const string PassphraseSetting = "passphrase";

    /// <summary>The setting for the folder on the server.</summary>
    public const string FolderSetting = "folder";

    /// <summary>The setting for the server's host key fingerprint.</summary>
    public const string HostKeySetting = "hostKey";

    /// <inheritdoc />
    public void Register(IPluginRegistry registry, IPluginContext context)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(context);
        registry.AddStorageKind(new StorageKind(Kind, "SFTP",
        [
            new SettingDefinition(HostSetting, "Server", SettingKind.Text)
            {
                Description = "The server's name or address, such as nas.local or 192.168.1.10.",
                Required = true,
                IsAddress = true
            },
            new SettingDefinition(PortSetting, "Port", SettingKind.Number) { Default = "22", IsAddress = true },
            new SettingDefinition(UserSetting, "User name", SettingKind.Text) { Required = true },
            new SettingDefinition(PasswordSetting, "Password", SettingKind.Secret)
            {
                Description = "Leave empty to sign in with a private key."
            },
            new SettingDefinition(KeySetting, "Private key", SettingKind.Secret)
            {
                Description = "The content of a private key file, such as ~/.ssh/id_ed25519, starting with -----BEGIN.",
                Multiline = true
            },
            new SettingDefinition(PassphraseSetting, "Passphrase", SettingKind.Secret)
            {
                Description = "The passphrase of the private key. Leave empty if it has none."
            },
            new SettingDefinition(FolderSetting, "Folder", SettingKind.Text)
            {
                Description = "Full path on the server, such as /srv/media, or a path relative to the home folder. Leave empty for the home folder."
            },
            new SettingDefinition(HostKeySetting, "Host key", SettingKind.Text)
            {
                Description = "Fingerprint of the server's host key, as shown by ssh-keygen -l, such as SHA256:uNiVztk…. Leave empty to see the server's key and confirm it when saving. Connections to a server with a different key are rejected."
            }
        ], Create)
        { Prepare = PrepareAsync });
    }

    /// <summary>The storage a location of this kind has, from its settings.</summary>
    /// <exception cref="ArgumentException">A setting can't be one, such as a port that isn't, or neither a password
    /// nor a key is given</exception>
    public static SftpStorage Create(IReadOnlyDictionary<string, string> settings) => new(OptionsOf(settings));

    /// <summary>
    /// A location's settings as they're given; without a host key, the server's has to be confirmed first, for which
    /// nothing is signed in with.
    /// </summary>
    /// <exception cref="SettingConfirmationException">The host key the server has, to confirm</exception>
    /// <exception cref="ArgumentException">A setting can't be one, or the server doesn't answer</exception>
    public static async Task<IReadOnlyDictionary<string, string>> PrepareAsync(IReadOnlyDictionary<string, string> settings, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (!string.IsNullOrWhiteSpace(settings.GetValueOrDefault(HostKeySetting)))
        {
            return settings;
        }
        // Whether the settings can be, before the server is asked
        using var storage = Create(settings);
        string key;
        try
        {
            key = await SftpStorage.ReadHostKeyAsync(storage.Options, cancellationToken).ConfigureAwait(false);
        }
        catch (TransferException ex)
        {
            throw new ArgumentException($"Couldn't retrieve the server's host key: {ex.Message}", ex);
        }
        throw new SettingConfirmationException(HostKeySetting, key, $"The host key of {storage.Options.Host} is {key}: confirm it before signing in there");
    }

    private static SftpOptions OptionsOf(IReadOnlyDictionary<string, string> settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var port = settings.GetValueOrDefault(PortSetting) is { Length: > 0 } text ? text.Trim() : "22";
        if (!int.TryParse(port, NumberStyles.None, CultureInfo.InvariantCulture, out var number) || number is < 1 or > 65535)
        {
            throw new ArgumentException($"{port} isn't a valid port");
        }
        return new SftpOptions(settings.GetValueOrDefault(HostSetting) ?? "", settings.GetValueOrDefault(UserSetting) ?? "")
        {
            Port = number,
            Password = Value(PasswordSetting),
            PrivateKey = Value(KeySetting),
            PrivateKeyPassphrase = Value(PassphraseSetting),
            Folder = settings.GetValueOrDefault(FolderSetting)?.Trim() ?? "",
            HostKeyFingerprint = Value(HostKeySetting)?.Trim()
        };

        string? Value(string key) => settings.GetValueOrDefault(key) is { Length: > 0 } value ? value : null;
    }
}
