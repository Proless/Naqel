using Naqel.Plugins;
using Naqel.Storage;

namespace Naqel.Contracts;

/// <summary>
/// Storage locations: places set up once, by name, that jobs save to and read from as <c>location://name/</c>.
/// </summary>
public interface ILocationOperations
{
    /// <summary>
    /// Every storage location, in the order they were added.
    /// </summary>
    Task<IReadOnlyList<LocationInfo>> ListAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// The kinds of storage a location can be, such as a folder, and the settings each needs.
    /// </summary>
    Task<IReadOnlyList<StorageKindInfo>> ListKindsAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Adds a storage location.
    /// </summary>
    /// <exception cref="NaqelException">There's already one with the name (<see cref="NaqelErrorCode.AlreadyExists"/>),
    /// or its kind or settings aren't valid (<see cref="NaqelErrorCode.InvalidArgument"/>)</exception>
    Task<LocationInfo> AddAsync(AddLocationRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// Removes a storage location. Jobs that save to it fail when they next need it.
    /// </summary>
    Task RemoveAsync(string name, CancellationToken cancellationToken = default);
}

/// <summary>
/// A storage location.
/// </summary>
/// <param name="Name">Its name</param>
/// <param name="Kind">The kind of storage, such as <c>folder</c></param>
/// <param name="Uri">How jobs refer to it, <c>location://name/</c></param>
public sealed record LocationInfo(string Name, string Kind, Uri Uri)
{
    /// <summary>What happens when a file is already there.</summary>
    public WriteMode Mode { get; init; } = WriteMode.Overwrite;

    /// <summary>Its settings, without the secret ones.</summary>
    public IReadOnlyDictionary<string, string> Settings { get; init; } = new Dictionary<string, string>();

    /// <summary>Whether jobs can use it now; not when the plugin for its kind isn't loaded, for example.</summary>
    public bool Available { get; init; } = true;

    /// <summary>Why it isn't available, or <c>null</c>.</summary>
    public string? Problem { get; init; }
}

/// <summary>
/// A storage location to add.
/// </summary>
/// <param name="Name">Its name: lowercase letters, digits and hyphens, starting and ending with a letter or digit</param>
/// <param name="Kind">The kind of storage, one of <see cref="ILocationOperations.ListKindsAsync"/></param>
public sealed record AddLocationRequest(string Name, string Kind)
{
    /// <summary>What happens when a file is already there.</summary>
    public WriteMode Mode { get; init; } = WriteMode.Overwrite;

    /// <summary>The settings the kind needs, secret ones included.</summary>
    public IReadOnlyDictionary<string, string> Settings { get; init; } = new Dictionary<string, string>();
}

/// <summary>
/// A kind of storage a location can be.
/// </summary>
/// <param name="Kind">Its name, such as <c>folder</c></param>
/// <param name="Title">What the UIs call it</param>
/// <param name="Settings">The settings a location of this kind needs</param>
public sealed record StorageKindInfo(string Kind, string Title, IReadOnlyList<SettingDefinition> Settings);
