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
    /// Keeps values, or deletes them, all in one step: where that fails or is cancelled, every one stays as it was.
    /// </summary>
    /// <param name="scope">The scope, such as a plugin's id</param>
    /// <param name="changes">The values, each of another key; the scope's others stay as they are</param>
    /// <param name="cancellationToken">Stops keeping them</param>
    Task SetAsync(string scope, IReadOnlyCollection<SettingChange> changes, CancellationToken cancellationToken);
}

/// <summary>
/// A setting's new value, for an <see cref="ISettingsStore"/> to keep.
/// </summary>
/// <param name="Key">The setting's key</param>
/// <param name="Value">The value, or <c>null</c> to delete it</param>
/// <param name="Secret">Whether the value is secret, such as a password, and kept encrypted</param>
public sealed record SettingChange(string Key, string? Value, bool Secret = false);
