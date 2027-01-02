using Naqel.Plugins;
using Naqel.Storage;

namespace Naqel.Contracts;

/// <summary>
/// Where transfers of some kind go: those from a site or a location, of a type, holding files of a type, or with a label. A rule is
/// for a transfer that has one of each it names; one that names none is for every transfer. A rule whose destination a transfer's engine can't save to, such
/// as a torrent's to WebDAV, isn't for that transfer.
/// </summary>
/// <param name="Destination">The location, or a folder in it, such as <c>location://media/</c></param>
public sealed record DestinationRule(Uri Destination)
{
    /// <summary>
    /// The folder in the destination, in the form <see cref="RelativePath"/> describes, with what's known of the transfer in it
    /// (<see cref="PathPattern"/>), such as <c>videos/{channel}</c>: any of <see cref="FolderNames"/>. A folder of which
    /// nothing is known is left out. Empty for the destination itself.
    /// </summary>
    public string Folder { get; init; } = "";

    /// <summary>The sites its transfers are from, such as <c>youtube.com</c>, their subdomains with them. With
    /// <see cref="Locations"/>, what its transfers are from: one of either; anything where both are empty.</summary>
    public IReadOnlyList<string> Sites { get; init; } = [];

    /// <summary>The storage locations its transfers read from, by name, such as <c>nas</c>.</summary>
    public IReadOnlyList<string> Locations { get; init; } = [];

    /// <summary>
    /// The types of its transfers, as each is when it goes where the rule says; any where it's empty. A move always says where it
    /// goes, so no rule is for one.
    /// </summary>
    public IReadOnlyList<TransferType> TransferTypes { get; init; } = [];

    /// <summary>What its transfers hold, by what takes most of their size; anything where it's empty.</summary>
    public IReadOnlyList<FileType> Types { get; init; } = [];

    /// <summary>The labels of which its transfers have one; any or none where it's empty.</summary>
    public IReadOnlyList<string> Labels { get; init; } = [];

    /// <summary>Whether it's used.</summary>
    public bool Enabled { get; init; } = true;

    /// <summary>Whether a user name or password is kept for <see cref="Destination"/>. Only Naqel says so; what's set is ignored.</summary>
    public bool HasPassword { get; init; }

    /// <summary>
    /// The names <see cref="Folder"/> can have in braces: the transfer's <c>site</c>, <c>type</c> of file, and <c>label</c> (the
    /// one the rule is for, or else its first), the <c>year</c> and <c>month</c>, and what its engine knows of what it
    /// holds (<see cref="TransferContent.Values"/>): the <c>title</c>, <c>artist</c>, <c>channel</c> and <c>playlist</c>.
    /// </summary>
    public static IReadOnlyList<string> FolderNames { get; } = ["site", "type", "label", "year", "month", "title", "artist", "channel", "playlist"];
}

/// <summary>
/// What a file is, by its name's extension.
/// </summary>
public enum FileType
{
    /// <summary>A video, such as <c>.mkv</c>.</summary>
    Video,

    /// <summary>Music or another sound, such as <c>.mp3</c>.</summary>
    Audio,

    /// <summary>A picture, such as <c>.jpg</c>.</summary>
    Picture,

    /// <summary>A document or a book, such as <c>.pdf</c>.</summary>
    Document,

    /// <summary>An archive, such as <c>.zip</c>.</summary>
    Archive,

    /// <summary>A program, a package or a disk image, such as <c>.exe</c> or <c>.iso</c>.</summary>
    Program,

    /// <summary>Anything else.</summary>
    Other
}
