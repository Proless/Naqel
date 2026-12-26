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
    /// Where a storage location really is, and how much room it has, as its storage says it, each kind in the same terms.
    /// The storage, which may be on another machine, is asked every five minutes at most; in between, this answers what it
    /// said last.
    /// </summary>
    /// <exception cref="NaqelException">There's no such location (<see cref="NaqelErrorCode.NotFound"/>), it isn't
    /// available (<see cref="NaqelErrorCode.InvalidState"/>), or its storage couldn't be asked, saying why (<see cref="NaqelErrorCode.Failed"/>)</exception>
    Task<LocationDetails> GetDetailsAsync(string name, CancellationToken cancellationToken = default);

    /// <summary>
    /// Goes on with a location's folder as it is, though the share or the disk it was on isn't there
    /// (<see cref="LocationDetails.Missing"/>), such as once the user has moved it to another disk; the jobs that waited
    /// for that go on, too.
    /// </summary>
    /// <returns>Where the location is now</returns>
    /// <exception cref="NaqelException">There's no such location (<see cref="NaqelErrorCode.NotFound"/>), or it isn't
    /// available (<see cref="NaqelErrorCode.InvalidState"/>)</exception>
    Task<LocationDetails> UseWithoutMountAsync(string name, CancellationToken cancellationToken = default);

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

    /// <summary>
    /// Makes an empty folder in a storage location, with the folders on the way (<see cref="StorageAbilities.Folders"/>).
    /// </summary>
    /// <exception cref="NaqelException">There's something at the path already (<see cref="NaqelErrorCode.AlreadyExists"/>),
    /// the path isn't valid (<see cref="NaqelErrorCode.InvalidArgument"/>), there's no such location
    /// (<see cref="NaqelErrorCode.NotFound"/>), it isn't available (<see cref="NaqelErrorCode.InvalidState"/>), its storage
    /// can't (<see cref="NaqelErrorCode.NotSupported"/>), or making it failed (<see cref="NaqelErrorCode.Failed"/>)</exception>
    Task<LocationItem> CreateFolderAsync(string name, string path, CancellationToken cancellationToken = default);

    /// <summary>
    /// Moves or renames a file or folder within a storage location (<see cref="StorageAbilities.Move"/>), making the folders
    /// on the way. Jobs keep in step: a completed one still finds its files, to delete them with it or to seed them.
    /// </summary>
    /// <returns>The file or folder where it is now</returns>
    /// <exception cref="NaqelException">A job that isn't completed uses it (<see cref="NaqelErrorCode.InvalidState"/>), and
    /// as <see cref="CreateFolderAsync"/></exception>
    Task<LocationItem> MoveAsync(string name, MoveItemRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes a file or folder of a storage location by moving it to the location's trash, a folder in the location, from
    /// which it can be restored until it's deleted for good; so its storage has to move and to delete
    /// (<see cref="StorageAbilities.Move"/>, <see cref="StorageAbilities.Delete"/>).
    /// </summary>
    /// <returns>What it is in the trash</returns>
    /// <exception cref="NaqelException">A job that isn't completed uses it, or one still shares it
    /// (<see cref="NaqelErrorCode.InvalidState"/>), and as <see cref="CreateFolderAsync"/></exception>
    Task<TrashedItem> TrashAsync(string name, string path, CancellationToken cancellationToken = default);

    /// <summary>
    /// What's in a storage location's trash, the latest first.
    /// </summary>
    Task<IReadOnlyList<TrashedItem>> ListTrashAsync(string name, CancellationToken cancellationToken = default);

    /// <summary>
    /// Moves something in a storage location's trash back to where it was.
    /// </summary>
    /// <returns>The file or folder where it was, and is again</returns>
    /// <exception cref="NaqelException">There's something else there now (<see cref="NaqelErrorCode.AlreadyExists"/>), and as
    /// <see cref="CreateFolderAsync"/></exception>
    Task<LocationItem> RestoreAsync(string name, string trashedId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes something in a storage location's trash for good.
    /// </summary>
    Task DeleteTrashedAsync(string name, string trashedId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes everything in a storage location's trash for good.
    /// </summary>
    Task EmptyTrashAsync(string name, CancellationToken cancellationToken = default);
}

/// <summary>
/// A file or folder to move or rename within its location.
/// </summary>
/// <param name="Path">Where it is, such as <c>films/new</c></param>
/// <param name="To">Where it goes, its name with it, such as <c>films/2026</c></param>
public sealed record MoveItemRequest(string Path, string To);

/// <summary>
/// A folder to make in a location.
/// </summary>
/// <param name="Path">The folder, such as <c>films/2026</c></param>
public sealed record CreateFolderRequest(string Path);

/// <summary>
/// A file or folder of a location to delete.
/// </summary>
/// <param name="Path">Where it is, such as <c>films/old.mkv</c></param>
public sealed record TrashItemRequest(string Path);

/// <summary>
/// A file or folder in a location's trash.
/// </summary>
/// <param name="Id">What it's restored or deleted for good by</param>
/// <param name="Name">Its name</param>
/// <param name="Path">Where it was in the location</param>
/// <param name="IsFolder">Whether it's a folder</param>
/// <param name="Deleted">When it was deleted</param>
public sealed record TrashedItem(string Id, string Name, string Path, bool IsFolder, DateTimeOffset Deleted)
{
    /// <summary>Its size in bytes, for a file whose size is known.</summary>
    public long? Size { get; init; }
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
/// <param name="Name">Its name in links, which stays</param>
/// <param name="Kind">The kind of storage, such as <c>folder</c></param>
/// <param name="Uri">How jobs refer to it, <c>location://name/</c></param>
public sealed record LocationInfo(string Name, string Kind, Uri Uri)
{
    /// <summary>What the user calls it, such as <c>Films on the NAS</c>, which the UIs show.</summary>
    public string Title { get; init; } = Name;

    /// <summary>Its settings, without the secret ones.</summary>
    public IReadOnlyDictionary<string, string> Settings { get; init; } = new Dictionary<string, string>();

    /// <summary>The keys of the secret settings that are set, whose values aren't shown.</summary>
    public IReadOnlyList<string> Secrets { get; init; } = [];

    /// <summary>Whether jobs can use it now; not when the plugin for its kind isn't loaded, for example.</summary>
    public bool Available { get; init; } = true;

    /// <summary>Why it isn't available, or <c>null</c>.</summary>
    public string? Problem { get; init; }

    /// <summary>
    /// What its storage can do, and so what can be done with what's in it: nothing while it isn't available. What's deleted
    /// goes to its trash first, so that takes moving as well as deleting.
    /// </summary>
    public StorageAbilities Abilities { get; init; } = new();
}

/// <summary>
/// A storage location to add.
/// </summary>
/// <param name="Name">
/// Its name in links: lowercase letters, digits and hyphens, starting and ending with a letter or digit; <c>null</c> for
/// one made from its title, such as <c>films-on-the-nas</c>
/// </param>
/// <param name="Kind">The kind of storage, one of <see cref="ILocationOperations.ListKindsAsync"/></param>
public sealed record AddLocationRequest(string? Name, string Kind)
{
    /// <summary>What the user calls it, any text no other location has, or <c>null</c> for its name.</summary>
    public string? Title { get; init; }

    /// <summary>The settings the kind needs, secret ones included.</summary>
    public IReadOnlyDictionary<string, string> Settings { get; init; } = new Dictionary<string, string>();
}

/// <summary>
/// What a storage location becomes.
/// </summary>
public sealed record UpdateLocationRequest
{
    /// <summary>What the user calls it, or <c>null</c> to leave it; its name in links stays.</summary>
    public string? Title { get; init; }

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
/// Where a location really is and how much room it has, in the same terms for every kind of storage; nothing where its
/// storage can't say.
/// </summary>
public sealed record LocationDetails
{
    /// <summary>The path of its folder on what holds it, such as <c>/downloads</c>, or <c>null</c> where its storage can't say.</summary>
    public string? Path { get; init; }

    /// <summary>
    /// What holds it: a disk, such as <c>/dev/sda1</c>, a network share, such as <c>10.0.0.2:/films</c>, or a server, such
    /// as <c>nas.example:22</c>; <c>null</c> where its storage can't say.
    /// </summary>
    public string? Backend { get; init; }

    /// <summary>The backend's file system or protocol, such as <c>ext4</c>, <c>nfs4</c> or <c>SFTP</c>, or <c>null</c> where its storage can't say.</summary>
    public string? BackendType { get; init; }

    /// <summary>The bytes that can still be written there, or <c>null</c> where its storage can't say, or has no limit.</summary>
    public long? Available { get; init; }

    /// <summary>All the bytes there's room for, written or not, or <c>null</c> where its storage can't say.</summary>
    public long? Total { get; init; }

    /// <summary>
    /// The share or disk its folder was on, such as <c>10.0.0.2:/films</c>, where that isn't there now, or <c>null</c>.
    /// Jobs that use the location wait until it's back, or the user goes on without it
    /// (<see cref="ILocationOperations.UseWithoutMountAsync"/>).
    /// </summary>
    public string? Missing { get; init; }

    /// <summary>Whether what's <see cref="Missing"/> is mounted, but doesn't answer, such as a share whose server is off.</summary>
    public bool Silent { get; init; }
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
