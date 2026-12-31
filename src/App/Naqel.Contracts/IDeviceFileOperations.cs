namespace Naqel.Contracts;

/// <summary>
/// The files of the user's own device, such as those dropped on a web page, which Naqel can't read by itself: whoever has
/// them sends each part as Naqel asks for it, and transfers read them as they do any other source.
/// </summary>
/// <remarks>
/// <see cref="AddAsync"/> says what there is, and a transfer is added for each link it answers. From then on whoever has the
/// files calls <see cref="NextAsync"/> again and again, for all of them at once, and answers each range with
/// <see cref="SendAsync"/>. Where nobody has asked or sent for a minute, the transfers wait in the queue
/// with an error that says so until someone does again. <c>DeviceFileSender</c> in <c>Naqel.Client</c> does this for
/// files of the computer it runs on.
/// </remarks>
public interface IDeviceFileOperations
{
    /// <summary>
    /// Announces files, which are sent only once a transfer reads them. Those with the same first folder belong together, and
    /// every other file is on its own; each has a link to add a transfer for. They're forgotten once their transfer is removed, or after a day without one.
    /// </summary>
    /// <exception cref="NaqelException">There are none or too many, two have the same path, or one's path or size can't be
    /// (<see cref="NaqelErrorCode.InvalidArgument"/>)</exception>
    Task<IReadOnlyList<DeviceFiles>> AddAsync(AddDeviceFilesRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// What was announced, such as to compare files the user chose again after the page that had them was closed.
    /// </summary>
    /// <exception cref="NaqelException">They were forgotten (<see cref="NaqelErrorCode.NotFound"/>)</exception>
    Task<DeviceFiles> GetAsync(string id, CancellationToken cancellationToken = default);

    /// <summary>
    /// Waits until a transfer wants part of a file, for 25 seconds at most, after which it's to be called again. Asking also
    /// says that the files can be sent, so transfers that waited for them go on. Whoever is sending three ranges already isn't given
    /// another, but goes on asking, and asks anew once one of them is done.
    /// </summary>
    Task<NextDeviceRange> NextAsync(NextDeviceRangeRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// Sends the range <see cref="NextAsync"/> asked for. Until it has begun, which can take a while behind a proxy, the caller says
    /// so as it asks for the next (<see cref="NextDeviceRangeRequest.Sending"/>), or the range is asked for again: at once where the caller says who it is (<see cref="NextDeviceRangeRequest.SenderId"/>), or after 15 seconds. It ends once the transfer has read all of
    /// it, so nothing is sent faster than the destination takes it. What's missing of a range that breaks off is asked for again.
    /// </summary>
    /// <param name="id">Which files (<see cref="DeviceFiles.Id"/>)</param>
    /// <param name="file">Which of them (<see cref="DeviceRange.File"/>)</param>
    /// <param name="offset">Where in the file the content starts (<see cref="DeviceRange.Offset"/>)</param>
    /// <param name="content">The range's bytes, or the first of them, where a proxy takes only so many at once; anything after them isn't read</param>
    /// <param name="cancellationToken">Stops sending</param>
    /// <exception cref="NaqelException">Nothing asked for this range, or no longer (<see cref="NaqelErrorCode.InvalidState"/>), or
    /// there were fewer bytes than that (<see cref="NaqelErrorCode.InvalidArgument"/>)</exception>
    Task SendAsync(string id, int file, long offset, Stream content, CancellationToken cancellationToken = default);

    /// <summary>
    /// Says that a file can't be sent, as it was changed or deleted on the device, so its transfer doesn't wait for it.
    /// </summary>
    Task RefuseAsync(string id, int file, CancellationToken cancellationToken = default);
}

/// <summary>
/// Files of the user's device to announce.
/// </summary>
/// <param name="Files">The files, 100,000 at most</param>
public sealed record AddDeviceFilesRequest(IReadOnlyList<DeviceFile> Files);

/// <summary>
/// A file of the user's device.
/// </summary>
/// <param name="Path">Its path from the folder the user chose, that folder included, such as <c>Trip/day 1/a.jpg</c>, or only its name</param>
/// <param name="Size">Its size in bytes</param>
public sealed record DeviceFile(string Path, long Size)
{
    /// <summary>When it was last changed, which with its size tells whether a file chosen again is the same.</summary>
    public DateTimeOffset? Modified { get; init; }
}

/// <summary>
/// A file, or a folder with its files, of the user's device.
/// </summary>
/// <param name="Id">Its id</param>
/// <param name="Name">The file's or the folder's name</param>
/// <param name="Link">The link to add a transfer for it by. A folder's has the files in the folder, as any folder's link has, so
/// <see cref="AddTransferRequest.Folder"/> keeps its name</param>
/// <param name="Files">Its files; a range names one by its place here (<see cref="DeviceRange.File"/>)</param>
public sealed record DeviceFiles(string Id, string Name, Uri Link, IReadOnlyList<DeviceFile> Files)
{
    /// <summary>Whether it's a folder.</summary>
    public bool IsFolder { get; init; }
}

/// <summary>
/// Which files can be sent.
/// </summary>
/// <param name="Ids">Their ids (<see cref="DeviceFiles.Id"/>)</param>
public sealed record NextDeviceRangeRequest(IReadOnlyCollection<string> Ids)
{
    /// <summary>The ranges the caller is sending now, which nobody else is asked for meanwhile.</summary>
    public IReadOnlyCollection<DeviceRange> Sending { get; init; } = [];

    /// <summary>
    /// Any id of the caller's own, the same each time it asks. A question it asked before gets nothing anymore, as it no longer waits
    /// for the answer, and what it was asked for but doesn't say it's sending never reached it, so that's asked for again at once.
    /// </summary>
    public string? SenderId { get; init; }

    /// <summary>
    /// Whether the files can't be sent from now on, as when the page that has them is closed; their transfers then wait at once, rather
    /// than after a minute, and nothing is answered.
    /// </summary>
    public bool IsLeaving { get; init; }
}

/// <summary>
/// What's wanted of the files that can be sent.
/// </summary>
/// <param name="Range">What to send now, or <c>null</c> for nothing yet</param>
/// <param name="Forgotten">The ids nothing will ask for anymore, as their transfer was removed</param>
public sealed record NextDeviceRange(DeviceRange? Range, IReadOnlyList<string> Forgotten);

/// <summary>
/// Part of a file to send.
/// </summary>
/// <param name="Id">Which files it's of (<see cref="DeviceFiles.Id"/>)</param>
/// <param name="File">Which of them, by its place in <see cref="DeviceFiles.Files"/>, from 0</param>
/// <param name="Offset">Where it starts</param>
/// <param name="Length">How many bytes it has, 8 MB at most</param>
public sealed record DeviceRange(string Id, int File, long Offset, long Length);
