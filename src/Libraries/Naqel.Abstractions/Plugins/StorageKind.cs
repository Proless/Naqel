using Naqel.Storage;

namespace Naqel.Plugins;

/// <summary>
/// A kind of storage a plugin brings, such as a cloud drive, which storage locations can use. Its title is English: the
/// plugin's catalogs word it as <c>storageKinds.&lt;kind&gt;.title</c>.
/// </summary>
/// <param name="Kind">The kind's stable name, such as <c>dropbox</c></param>
/// <param name="Title">Its name, to show</param>
/// <param name="Settings">What a location of this kind needs to be set up</param>
/// <param name="Create">Makes a storage from a location's values for <paramref name="Settings"/></param>
public sealed record StorageKind(string Kind, string Title, IReadOnlyList<SettingDefinition> Settings, Func<IReadOnlyDictionary<string, string>, IStorage> Create)
{
    /// <summary>
    /// Makes a location's values ready before it's added, changed or tried, or <c>null</c> where they're used as given. It gets
    /// them checked and with their defaults, and only those of
    /// <see cref="Settings"/> are kept; it throws <see cref="ArgumentException"/> where the location can't be, saying why,
    /// and <see cref="SettingConfirmationException"/> where the user has to confirm a value first, such as a server's host key.
    /// </summary>
    public Func<IReadOnlyDictionary<string, string>, CancellationToken, Task<IReadOnlyDictionary<string, string>>>? Prepare { get; init; }
}
