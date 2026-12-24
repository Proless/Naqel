using Naqel.Contracts;
using Naqel.Plugins;

namespace Naqel.Application;

/// <summary>
/// What files are, by their names' extensions.
/// </summary>
internal static class FileTypes
{
    private static readonly Dictionary<string, FileType> Known = new (FileType Type, string Extensions)[]
    {
        (FileType.Video, "3g2 3gp asf avi divx f4v flv h264 h265 hevc m2ts m2v m4v mkv mov mp4 mpe mpeg mpg mts mxf ogm ogv qt rm rmvb ts vob webm wmv"),
        (FileType.Audio, "aac ac3 aif aiff alac amr ape dff dsf dts flac m3u m3u8 m4a m4b mid midi mka mp2 mp3 mpc oga ogg opus ra wav weba wma wv"),
        (FileType.Picture, "ai avif bmp cr2 dng eps gif heic heif ico jfif jpeg jpg jxl nef odg png psd raw svg tga tif tiff webp xcf"),
        (FileType.Document, "azw azw3 cbr cbz csv djvu doc docm docx epub fb2 htm html key md mobi numbers odp ods odt pages pdf ppt pptx ps rtf tex txt xls xlsm xlsx xml"),
        (FileType.Archive, "7z ace arj bz2 cab gz lz lz4 lzh lzma rar tar tbz2 tgz txz xz z zip zipx zst"),
        (FileType.Program, "apk appimage appx bat bin cmd deb dmg exe flatpak img iso jar msi msix pkg rpm run sh snap vhd vhdx vmdk xapk")
    }.SelectMany(each => each.Extensions.Split(' ').Select(extension => (extension, each.Type))).ToDictionary(StringComparer.OrdinalIgnoreCase);

    /// <summary>What a file is, by its name; a part of an archive, such as <c>.r00</c>, <c>.001</c> or <c>.z01</c>, as its archive.</summary>
    public static FileType Of(string name)
    {
        var extension = Path.GetExtension(name).TrimStart('.');
        return Known.TryGetValue(extension, out var type) ? type
            : extension.Length == 3 && extension[0] is 'r' or 'R' or 'z' or 'Z' or '0' && extension[1..].All(char.IsAsciiDigit) ? FileType.Archive
            : FileType.Other;
    }

    /// <summary>What most of some files are, by their sizes, or by how many where those aren't known; <c>null</c> for none.</summary>
    public static FileType? Of(IReadOnlyList<ContentFile> files) => files.Count == 0
        ? null
        : files.GroupBy(file => Of(file.Name)).OrderByDescending(type => type.Sum(file => file.Length ?? 0)).ThenByDescending(type => type.Count()).First().Key;

    /// <summary>The folder a rule's <c>{type}</c> stands for, the same whatever language Naqel speaks, so it stays one folder.</summary>
    public static string FolderOf(FileType type) => type switch
    {
        FileType.Video => "Videos",
        FileType.Audio => "Music",
        FileType.Picture => "Pictures",
        FileType.Document => "Documents",
        FileType.Archive => "Archives",
        FileType.Program => "Programs",
        _ => "Other"
    };
}
