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
    /// Changes a storage location: what happens when a file is already there, and its settings, which replace those it
    /// had. A secret setting not given keeps its value; one given as empty has none. Its name and kind stay, as jobs
    /// refer to it by name. Jobs that use it go on with the storage they had, and use the new one when they next need it.
    /// </summary>
    /// <exception cref="NaqelException">There's no such location (<see cref="NaqelErrorCode.NotFound"/>), its settings
    /// aren't valid (<see cref="NaqelErrorCode.InvalidArgument"/>), or no plugin offers its kind now
    /// (<see cref="NaqelErrorCode.InvalidState"/>)</exception>
    Task<LocationInfo> UpdateAsync(string name, UpdateLocationRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// Tries a storage location as it's kept: that its folder can be listed, and that a file can be written there and
    /// deleted again, where its storage can delete. Nothing else in it changes.
    /// </summary>
    /// <exception cref="NaqelException">There's no such location (<see cref="NaqelErrorCode.NotFound"/>), it isn't
    /// available (<see cref="NaqelErrorCode.InvalidState"/>), or it doesn't work, saying why (<see cref="NaqelErrorCode.Failed"/>)</exception>
    Task<LocationTest> TestAsync(string name, CancellationToken cancellationToken = default);

    /// <summary>
    /// Tries a location's settings before they're kept, as <see cref="TestAsync"/> tries
    /// one that is: what a location being added or changed would be.
    /// </summary>
    /// <exception cref="NaqelException">There's no location <see cref="TestLocationRequest.Name"/>
    /// (<see cref="NaqelErrorCode.NotFound"/>), the kind or the settings aren't valid (<see cref="NaqelErrorCode.InvalidArgument"/>),
    /// or the location wouldn't work, saying why (<see cref="NaqelErrorCode.Failed"/>)</exception>
    Task<LocationTest> TestSettingsAsync(TestLocationRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// How much room a storage location has, as its storage says it: the disk's free space for a folder, a server's quota.
    /// </summary>
    /// <exception cref="NaqelException">There's no such location (<see cref="NaqelErrorCode.NotFound"/>), it isn't
    /// available (<see cref="NaqelErrorCode.InvalidState"/>), or its storage couldn't be asked, saying why (<see cref="NaqelErrorCode.Failed"/>)</exception>
    Task<LocationSpace> GetSpaceAsync(string name, CancellationToken cancellationToken = default);

    /// <summary>
    /// Removes a storage location. Jobs that save to it fail when they next need it.
    /// </summary>
    Task RemoveAsync(string name, CancellationToken cancellationToken = default);

    /// <summary>
    /// What's in a folder of a storage location, its folders first, then its files, each by name: to pick what to
    /// upload or copy.
    /// </summary>
    /// <param name="name">The location's name</param>
    /// <param name="path">The folder, in the form <see cref="RelativePath"/> describes, such as <c>photos/2026</c>;
    /// empty for the location's root</param>
    /// <param name="cancellationToken">Stops listing</param>
    /// <exception cref="NaqelException">There's no such location or folder (<see cref="NaqelErrorCode.NotFound"/>),
    /// the path isn't valid (<see cref="NaqelErrorCode.InvalidArgument"/>), or the location isn't available
    /// (<see cref="NaqelErrorCode.InvalidState"/>)</exception>
    Task<IReadOnlyList<LocationItem>> BrowseAsync(string name, string path = "", CancellationToken cancellationToken = default);
}

/// <summary>
/// A folder or file in a storage location.
/// </summary>
/// <param name="Name">Its name</param>
/// <param name="Path">Its path in the location, such as <c>photos/2026</c>, which browses a folder</param>
/// <param name="IsFolder">Whether it's a folder</param>
/// <param name="Uri">How a job refers to it, such as <c>location://media/photos/</c>; a folder's ends with <c>/</c></param>
public sealed record LocationItem(string Name, string Path, bool IsFolder, Uri Uri)
{
    /// <summary>Its size in bytes, for a file whose size is known.</summary>
    public long? Size { get; init; }

    /// <summary>When it last changed, where the storage says.</summary>
    public DateTimeOffset? Modified { get; init; }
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

    /// <summary>The keys of the secret settings that are set, whose values aren't shown.</summary>
    public IReadOnlyList<string> Secrets { get; init; } = [];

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
/// What a storage location becomes.
/// </summary>
public sealed record UpdateLocationRequest
{
    /// <summary>What happens when a file is already there.</summary>
    public WriteMode Mode { get; init; } = WriteMode.Overwrite;

    /// <summary>The settings the kind needs; a secret one not given keeps its value, and one given as empty has none.</summary>
    public IReadOnlyDictionary<string, string> Settings { get; init; } = new Dictionary<string, string>();
}

/// <summary>
/// A location's settings to try before they're kept.
/// </summary>
/// <param name="Kind">The kind of storage, one of <see cref="ILocationOperations.ListKindsAsync"/></param>
public sealed record TestLocationRequest(string Kind)
{
    /// <summary>
    /// The location being changed, whose secrets count where none is given, or <c>null</c> for one being added.
    /// </summary>
    public string? Name { get; init; }

    /// <summary>The settings the kind needs; with <see cref="Name"/>, a secret one not given is the location's.</summary>
    public IReadOnlyDictionary<string, string> Settings { get; init; } = new Dictionary<string, string>();
}

/// <summary>
/// How a location that works was tried.
/// </summary>
/// <param name="Written">Whether a file was written there and deleted again; not where its storage can't delete</param>
public sealed record LocationTest(bool Written);

/// <summary>
/// How much room a location has; nothing where its storage can't say.
/// </summary>
public sealed record LocationSpace
{
    /// <summary>The bytes that can still be written there, or <c>null</c> where its storage can't say, or has no limit.</summary>
    public long? Available { get; init; }

    /// <summary>All the bytes there's room for, written or not, or <c>null</c> where its storage can't say.</summary>
    public long? Total { get; init; }
}

/// <summary>
/// A kind of storage a location can be.
/// </summary>
/// <param name="Kind">Its name, such as <c>folder</c></param>
/// <param name="Title">What the UIs call it</param>
/// <param name="Settings">The settings a location of this kind needs</param>
public sealed record StorageKindInfo(string Kind, string Title, IReadOnlyList<SettingDefinition> Settings)
{
    /// <summary>The id of the plugin it comes from, whose catalogs word it, or <c>null</c> for Naqel's own.</summary>
    public string? PluginId { get; init; }
}
