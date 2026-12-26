using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using Naqel.Storage;

namespace Naqel.Files;

/// <summary>
/// Asks the system which file system a folder is on, and how much room that has: a disk's, a network share's, or
/// whatever else is mounted there.
/// </summary>
internal static class FileSystems
{
    // As many as Linux follows in one path
    private const int MostLinks = 40;

    /// <summary>
    /// The room for a folder that's there, and what it's on, as far as the system can say. A network share
    /// whose server doesn't answer keeps this waiting for as long as the system does, which may be forever.
    /// </summary>
    public static StorageDetails DetailsOf(string folder)
    {
        try
        {
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                return WindowsDetailsOf(folder);
            }
            // Any path names the file system it's on
            var drive = new DriveInfo(folder);
            if (!drive.IsReady)
            {
                return new StorageDetails();
            }
            // Asked first, as that has a share that's mounted on its first use be there
            var space = new StorageDetails { Available = drive.AvailableFreeSpace, Total = drive.TotalSize };
            var mount = MountOf(folder);
            return space with { Backend = mount?.Device, BackendType = mount?.FileSystem };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return new StorageDetails();
        }
    }

    private static (string FileSystem, string Device)? MountOf(string folder)
    {
        try
        {
            return MountOf(File.ReadAllLines("/proc/self/mountinfo"), Resolve(folder));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The room is still right
            return null;
        }
    }

    /// <summary>
    /// The mount a path without links is on, from the lines of Linux's <c>/proc/self/mountinfo</c>: its file system,
    /// such as <c>nfs4</c>, and its device, such as <c>10.0.0.2:/films</c>.
    /// </summary>
    /// <remarks>
    /// Found as the system goes along a path, from the root's mount into those mounted on it, as a mount can lie over
    /// another one, at the same folder or one above it, which the longest folder alone would get wrong.
    /// </remarks>
    public static (string FileSystem, string Device)? MountOf(IEnumerable<string> mountInfo, string path)
    {
        var mounts = mountInfo.Select(Parse).OfType<Mount>().ToList();
        var ids = new HashSet<string>(mounts.Select(mount => mount.Id), StringComparer.Ordinal);
        var on = mounts.FirstOrDefault(mount => mount.Folder == "/" && (mount.Parent == mount.Id || !ids.Contains(mount.Parent)));
        if (on == null)
        {
            return null;
        }
        // Each is gone into once, so this ends whatever the file says
        while (mounts.Remove(on))
        {
            var next = mounts.Where(mount => mount.Parent == on.Id && Contains(mount.Folder, path)).OrderBy(mount => mount.Folder.Length).FirstOrDefault();
            if (next == null)
            {
                break;
            }
            on = next;
        }
        return (on.FileSystem, on.Device);
    }

    private static bool Contains(string folder, string path) =>
        folder == "/" || path == folder || path.StartsWith(folder + "/", StringComparison.Ordinal);

    // Such as: 36 35 98:0 /mnt1 /mnt2 rw,noatime master:1 - ext3 /dev/root rw,errors=continue
    private static Mount? Parse(string line)
    {
        var fields = line.Split(' ');
        var end = Array.IndexOf(fields, "-");
        return end >= 6 && fields.Length > end + 2
            ? new Mount(fields[0], fields[1], Unescape(fields[4]), Unescape(fields[end + 1]), Unescape(fields[end + 2]))
            : null;
    }

    // Spaces, tabs, line ends and backslashes are written as three octal digits, such as \040
    private static string Unescape(string text)
    {
        var plain = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '\\' && i + 3 < text.Length && text[i + 1] is >= '0' and <= '3' && text[i + 2] is >= '0' and <= '7' && text[i + 3] is >= '0' and <= '7')
            {
                plain.Append((char)(((text[i + 1] - '0') << 6) | ((text[i + 2] - '0') << 3) | (text[i + 3] - '0')));
                i += 3;
            }
            else
            {
                plain.Append(text[i]);
            }
        }
        return plain.ToString();
    }

    /// <summary>
    /// A folder's path with every link in it followed, as mounts are listed by where they really are.
    /// </summary>
    internal static string Resolve(string folder)
    {
#if NET
        var left = new Stack<string>(Enumerable.Reverse(folder.Split('/', StringSplitOptions.RemoveEmptyEntries)));
        var resolved = "/";
        var links = 0;
        while (left.Count > 0)
        {
            var name = left.Pop();
            if (name == ".")
            {
                continue;
            }
            if (name == "..")
            {
                resolved = Path.GetDirectoryName(resolved) ?? "/";
                continue;
            }
            var path = Path.Combine(resolved, name);
            if (new DirectoryInfo(path).LinkTarget is not { } target || ++links > MostLinks)
            {
                resolved = path;
                continue;
            }
            if (target.StartsWith('/'))
            {
                resolved = "/";
            }
            foreach (var part in Enumerable.Reverse(target.Split('/', StringSplitOptions.RemoveEmptyEntries)))
            {
                left.Push(part);
            }
        }
        return resolved;
#else
        return folder;
#endif
    }

    // By the folder, not its drive's letter: another disk or a share may be mounted in it, and a share needs no letter
    private static StorageDetails WindowsDetailsOf(string folder)
    {
        var path = folder[folder.Length - 1] == '\\' ? folder : folder + "\\";
        if (!GetDiskFreeSpaceEx(path, out var available, out var total, out _))
        {
            return new StorageDetails();
        }
        var space = new StorageDetails { Available = (long)Math.Min(available, long.MaxValue), Total = (long)Math.Min(total, long.MaxValue) };
        var root = new char[path.Length + 2];
        if (!GetVolumePathName(path, root, (uint)root.Length))
        {
            return space;
        }
        var device = TextOf(root);
        var name = new char[261];
        return space with
        {
            Backend = device,
            BackendType = GetVolumeInformation(device, null, 0, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, name, (uint)name.Length) ? TextOf(name) : null
        };
    }

    private static string TextOf(char[] buffer)
    {
        var end = Array.IndexOf(buffer, '\0');
        return new string(buffer, 0, end < 0 ? buffer.Length : end);
    }

    [DllImport("kernel32.dll", EntryPoint = "GetDiskFreeSpaceExW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetDiskFreeSpaceEx(string folder, out ulong available, out ulong total, out ulong free);

    [DllImport("kernel32.dll", EntryPoint = "GetVolumePathNameW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetVolumePathName(string path, [Out] char[] root, uint length);

    [DllImport("kernel32.dll", EntryPoint = "GetVolumeInformationW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetVolumeInformation(string root, char[]? label, uint labelLength, IntPtr serial, IntPtr longestName, IntPtr flags, [Out] char[] fileSystem, uint fileSystemLength);

    private sealed record Mount(string Id, string Parent, string Folder, string FileSystem, string Device);
}
