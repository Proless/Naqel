using Naqel.Plugins;
using Naqel.Storage;

namespace Naqel.Contracts;

/// <summary>
/// Storage locations: places set up once, by name, that transfers save to and read from as <c>location://name/</c>.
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
    /// had. A secret setting not given keeps its value; one given as empty has none. Its name and kind stay, as transfers
    /// refer to it by name. Transfers that use it go on with the storage they had, and use the new one when they next need it.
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
    /// (<see cref="LocationDetails.Missing"/>), such as once the user has moved it to another disk; the transfers that waited
    /// for that go on, too.
    /// </summary>
    /// <returns>Where the location is now</returns>
    /// <exception cref="NaqelException">There's no such location (<see cref="NaqelErrorCode.NotFound"/>), or it isn't
    /// available (<see cref="NaqelErrorCode.InvalidState"/>)</exception>
    Task<LocationDetails> UseWithoutMountAsync(string name, CancellationToken cancellationToken = default);

    /// <summary>
    /// Removes a storage location. Transfers that save to it fail when they next need it.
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
    /// on the way. Transfers keep in step: a completed one still finds its files, to delete them with it or to seed them.
    /// </summary>
    /// <returns>The file or folder where it is now</returns>
    /// <exception cref="NaqelException">A transfer that isn't completed uses it (<see cref="NaqelErrorCode.InvalidState"/>), and
    /// as <see cref="CreateFolderAsync"/></exception>
    Task<LocationItem> MoveAsync(string name, MoveItemRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes a file or folder of a storage location by moving it to the location's trash, a folder in the location, from
    /// which it can be restored until it's deleted for good; so its storage has to move and to delete
    /// (<see cref="StorageAbilities.Move"/>, <see cref="StorageAbilities.Delete"/>).
    /// </summary>
    /// <returns>What it is in the trash</returns>
    /// <exception cref="NaqelException">A transfer that isn't completed uses it, or one still shares it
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

    /// <summary>
    /// Reads a file of a storage location, or a folder with everything in it as a ZIP file, whose content is as good as a
    /// file's: its length and version are known, and it can be read from anywhere, so reading it can go on after a break.
    /// </summary>
    /// <param name="name">The location's name</param>
    /// <param name="path">The file or folder, such as <c>photos/2026</c>; empty for all of the location</param>
    /// <param name="cancellationToken">Stops opening it</param>
    /// <returns>The content, to be disposed of; reading it throws <see cref="NaqelException"/> where it can't go on, such as
    /// when it changed meanwhile</returns>
    /// <exception cref="NaqelException">There's no such location, file or folder (<see cref="NaqelErrorCode.NotFound"/>),
    /// the path isn't valid (<see cref="NaqelErrorCode.InvalidArgument"/>), the location isn't available
    /// (<see cref="NaqelErrorCode.InvalidState"/>), or reading it failed (<see cref="NaqelErrorCode.Failed"/>)</exception>
    Task<LocationContent> OpenReadAsync(string name, string path = "", CancellationToken cancellationToken = default);

    /// <summary>
    /// Puts several files and folders of a storage location together, to be read as one ZIP file with
    /// <see cref="OpenArchiveAsync"/>. Only which they are is kept, until nobody has read it for a week; the ZIP file is made
    /// as it's read, of what they are then.
    /// </summary>
    /// <returns>The archive, the same whenever it's asked for with the same files and folders</returns>
    /// <exception cref="NaqelException">There's no such location (<see cref="NaqelErrorCode.NotFound"/>), or there are no paths,
    /// or one isn't valid (<see cref="NaqelErrorCode.InvalidArgument"/>)</exception>
    Task<LocationArchive> CreateArchiveAsync(string name, CreateArchiveRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// Reads an archive as a ZIP file, called what the folder is called that all of it is in, whose content is as
    /// <see cref="OpenReadAsync"/> gives a folder's.
    /// </summary>
    /// <param name="name">The location's name</param>
    /// <param name="archiveId">The archive</param>
    /// <param name="cancellationToken">Stops opening it</param>
    /// <returns>The content, to be disposed of</returns>
    /// <exception cref="NaqelException">There's no such location or archive, or a file or folder of it is gone
    /// (<see cref="NaqelErrorCode.NotFound"/>), and as <see cref="OpenReadAsync"/></exception>
    Task<LocationContent> OpenArchiveAsync(string name, string archiveId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Begins writing a file in a storage location, whose content is sent with <see cref="WriteUploadAsync"/>, in as many
    /// parts as it takes, and which gets its name with <see cref="CompleteUploadAsync"/>, once it's whole. An upload nobody
    /// has written to for a day is canceled.
    /// </summary>
    /// <exception cref="NaqelException">There's something at the path already (<see cref="NaqelErrorCode.AlreadyExists"/>),
    /// the path or the length isn't valid (<see cref="NaqelErrorCode.InvalidArgument"/>), there's no such location
    /// (<see cref="NaqelErrorCode.NotFound"/>), it isn't available, or something else is writing the file
    /// (<see cref="NaqelErrorCode.InvalidState"/>), or its storage failed (<see cref="NaqelErrorCode.Failed"/>)</exception>
    Task<LocationUpload> CreateUploadAsync(string name, CreateUploadRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// How far an upload is, such as to go on after a break with what <see cref="LocationUpload.Written"/> lacks.
    /// </summary>
    /// <exception cref="NaqelException">There's no such location or upload (<see cref="NaqelErrorCode.NotFound"/>)</exception>
    Task<LocationUpload> GetUploadAsync(string name, string uploadId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Writes a part of an upload's content. Where it breaks off, what arrived is kept, and a new part goes on after it. With
    /// <see cref="LocationUpload.AnyOrder"/>, several parts can be written at once; a part that begins within one that's
    /// still being written takes over from it, such as after a connection that's gone without the server knowing.
    /// </summary>
    /// <param name="name">The location's name</param>
    /// <param name="uploadId">The upload</param>
    /// <param name="offset">Where in the file the part begins; without <see cref="LocationUpload.AnyOrder"/>, no further than
    /// what's written goes</param>
    /// <param name="content">The part, read to its end</param>
    /// <param name="cancellationToken">Stops writing, which keeps what arrived</param>
    /// <returns>How far the upload is now</returns>
    /// <exception cref="NaqelException">There's no such location or upload (<see cref="NaqelErrorCode.NotFound"/>), the part
    /// is beyond the file's length (<see cref="NaqelErrorCode.InvalidArgument"/>), it isn't where the content goes on, or the
    /// location isn't available (<see cref="NaqelErrorCode.InvalidState"/>), or writing it failed
    /// (<see cref="NaqelErrorCode.Failed"/>)</exception>
    Task<LocationUpload> WriteUploadAsync(string name, string uploadId, long offset, Stream content, CancellationToken cancellationToken = default);

    /// <summary>
    /// Gives an upload's file its name, once all of its content is written. Asked again, it answers the same.
    /// </summary>
    /// <returns>The file, whose name differs from the one asked for where it's kept beside another
    /// (<see cref="WriteMode.KeepBoth"/>)</returns>
    /// <exception cref="NaqelException">Some of the content is missing, or the location isn't available
    /// (<see cref="NaqelErrorCode.InvalidState"/>), another file took the name (<see cref="NaqelErrorCode.AlreadyExists"/>),
    /// there's no such location or upload (<see cref="NaqelErrorCode.NotFound"/>), or its storage failed
    /// (<see cref="NaqelErrorCode.Failed"/>)</exception>
    Task<LocationItem> CompleteUploadAsync(string name, string uploadId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Cancels an upload and deletes what was written of it; one that's complete keeps its file.
    /// </summary>
    /// <exception cref="NaqelException">There's no such location or upload (<see cref="NaqelErrorCode.NotFound"/>)</exception>
    Task CancelUploadAsync(string name, string uploadId, CancellationToken cancellationToken = default);
}

/// <summary>
/// What's read of a file of a location, or of a folder as a ZIP file.
/// </summary>
/// <param name="name">What it's called when it's saved, such as <c>photos.zip</c></param>
/// <param name="contentType">Its media type</param>
/// <param name="content">The content, which can seek where <see cref="Version"/> and <see cref="Length"/> are known</param>
public sealed class LocationContent(string name, string contentType, Stream content) : IAsyncDisposable
{
    /// <summary>What it's called when it's saved, such as <c>photos.zip</c>.</summary>
    public string Name { get; } = name;

    /// <summary>Its media type, such as <c>application/zip</c>.</summary>
    public string ContentType { get; } = contentType;

    /// <summary>
    /// The content. Where <see cref="Length"/> and <see cref="Version"/> are known it can seek, without reading what it skips.
    /// </summary>
    public Stream Content { get; } = content;

    /// <summary>Its length in bytes, or <c>null</c> where the storage can't say.</summary>
    public long? Length { get; init; }

    /// <summary>
    /// What changes whenever the content does, so what was read before can go on; <c>null</c> where the storage can't say.
    /// </summary>
    public string? Version { get; init; }

    /// <summary>When it last changed, where the storage says.</summary>
    public DateTimeOffset? Modified { get; init; }

    /// <inheritdoc />
    public ValueTask DisposeAsync() => Content.DisposeAsync();
}

/// <summary>
/// Files and folders of a location to read as one ZIP file.
/// </summary>
/// <param name="Paths">Where they are, such as <c>photos/2026</c> and <c>photos/list.txt</c></param>
public sealed record CreateArchiveRequest(IReadOnlyList<string> Paths);

/// <summary>
/// Files and folders of a location that are read as one ZIP file.
/// </summary>
/// <param name="Id">What it's read by</param>
/// <param name="Paths">What's in it, in order, without what's in a folder that is itself</param>
public sealed record LocationArchive(string Id, IReadOnlyList<string> Paths);

/// <summary>
/// A file to write in a location.
/// </summary>
/// <param name="Path">The file, such as <c>photos/2026/beach.jpg</c>, whose folders are made for it</param>
/// <param name="Length">Its length in bytes</param>
public sealed record CreateUploadRequest(string Path, long Length)
{
    /// <summary>What happens when a file is there already.</summary>
    public WriteMode Mode { get; init; } = WriteMode.Fail;
}

/// <summary>
/// A file being written in a location.
/// </summary>
/// <param name="Id">What it's written, completed or canceled by</param>
/// <param name="Path">The file it becomes</param>
/// <param name="Length">Its length in bytes</param>
public sealed record LocationUpload(string Id, string Path, long Length)
{
    /// <summary>What's written and kept of it, in order, with nothing between two that touch.</summary>
    public IReadOnlyList<ContentRange> Written { get; init; } = [];

    /// <summary>
    /// Whether its parts can be written in any order, several at once, and go on after Naqel restarted; otherwise, as on a
    /// WebDAV server, each part begins where the one before ended, and nothing's written any more once Naqel restarted, or
    /// the server refused a part.
    /// </summary>
    public bool AnyOrder { get; init; }
}

/// <summary>
/// A part of a file's content.
/// </summary>
/// <param name="Offset">Where it begins</param>
/// <param name="Length">How many bytes it has</param>
public sealed record ContentRange(long Offset, long Length);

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
/// <param name="Uri">How a transfer refers to it, such as <c>location://media/photos/</c>; a folder's ends with <c>/</c></param>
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
/// <param name="Uri">How transfers refer to it, <c>location://name/</c></param>
public sealed record LocationInfo(string Name, string Kind, Uri Uri)
{
    /// <summary>What the user calls it, such as <c>Films on the NAS</c>, which the UIs show.</summary>
    public string Title { get; init; } = Name;

    /// <summary>
    /// How many transfers may run at once that read from it or save to it, 0 for any number; <c>null</c> for as many as with any site
    /// (<see cref="NaqelSettings.MaxActiveTransfersPerHost"/>), or for a folder of the computer any number.
    /// </summary>
    public int? MaxActiveTransfers { get; init; }

    /// <summary>Its settings, without the secret ones.</summary>
    public IReadOnlyDictionary<string, string> Settings { get; init; } = new Dictionary<string, string>();

    /// <summary>The keys of the secret settings that are set, whose values aren't shown.</summary>
    public IReadOnlyList<string> Secrets { get; init; } = [];

    /// <summary>Whether transfers can use it now; not when the plugin for its kind isn't loaded, for example.</summary>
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

    /// <summary>How many transfers may use it at once, 0 for any number, or <c>null</c> (<see cref="LocationInfo.MaxActiveTransfers"/>).</summary>
    public int? MaxActiveTransfers { get; init; }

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

    /// <summary>How many transfers may use it at once, 0 for any number, or <c>null</c>, which takes away a limit it had
    /// (<see cref="LocationInfo.MaxActiveTransfers"/>).</summary>
    public int? MaxActiveTransfers { get; init; }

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
    /// Transfers that use the location wait until it's back, or the user goes on without it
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
