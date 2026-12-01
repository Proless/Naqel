namespace Naqel.Manager;

/// <summary>
/// Where settings are kept, by scope, such as a plugin's id. A host keeps secret values, such as those of
/// <see cref="Plugins.SettingKind.Secret"/> settings, encrypted.
/// </summary>
public interface ISettingsStore
{
    /// <summary>
    /// Every value kept in <paramref name="scope"/>, by key.
    /// </summary>
    Task<IReadOnlyDictionary<string, string>> GetAllAsync(string scope, CancellationToken cancellationToken);

    /// <summary>
    /// Keeps a value, or deletes it when <paramref name="value"/> is <c>null</c>.
    /// </summary>
    /// <param name="scope">The scope, such as a plugin's id</param>
    /// <param name="key">The setting's key</param>
    /// <param name="value">The value, or <c>null</c> to delete it</param>
    /// <param name="secret">Whether the value is secret, such as a password, and kept encrypted</param>
    /// <param name="cancellationToken">Stops keeping it</param>
    Task SetAsync(string scope, string key, string? value, bool secret, CancellationToken cancellationToken);
}
