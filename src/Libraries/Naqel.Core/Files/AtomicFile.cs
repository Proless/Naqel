using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Naqel.Storage;

namespace Naqel.Files;

/// <summary>
/// Gives files their names in one step, which .NET's own moves don't on every system: on Linux, one that isn't to replace
/// anything looks first and replaces what comes meanwhile.
/// </summary>
internal static class AtomicFile
{
    private const int CurrentFolder = -100; // AT_FDCWD
    private const uint NoReplace = 1; // RENAME_NOREPLACE
    private const int CloseOnExec = 0x80000; // O_CLOEXEC
    private const int Exists = 17; // EEXIST
    private const int OtherFileSystem = 18; // EXDEV
    private const int NotSameDevice = unchecked((int)0x80070011); // ERROR_NOT_SAME_DEVICE

    /// <summary>How a move ended.</summary>
    public enum Outcome
    {
        /// <summary>The file has its new name.</summary>
        Moved,

        /// <summary>Something has that name, which it wasn't to replace.</summary>
        NameTaken,

        /// <summary>The new name is on another file system, where only a copy can go.</summary>
        OtherFileSystem
    }

    /// <summary>
    /// Whether a file or folder is at <paramref name="path"/>.
    /// </summary>
    public static bool IsTaken(string path) => File.Exists(path) || Directory.Exists(path);

    /// <summary>
    /// Moves a file as <see cref="Move"/> does and puts its new name on the disk, one at a time for each name: Windows
    /// doesn't replace a file that's open, as it is while another that took the name flushes it.
    /// </summary>
    public static async Task<Outcome> TakeNameAsync(string from, string to, bool replace, CancellationToken cancellationToken)
    {
        using var held = await PathLock.AcquireAsync(Path.GetDirectoryName(to)!, Path.GetFileName(to), cancellationToken).ConfigureAwait(false);
        var outcome = Move(from, to, replace);
        if (outcome == Outcome.Moved)
        {
            FlushName(to);
        }
        return outcome;
    }

    /// <summary>
    /// Renames a folder with everything in it, never over what's there, and puts its new name on the disk.
    /// </summary>
    public static async Task<Outcome> MoveFolderAsync(string from, string to, CancellationToken cancellationToken)
    {
        using var held = await PathLock.AcquireAsync(Path.GetDirectoryName(to)!, Path.GetFileName(to), cancellationToken).ConfigureAwait(false);
        var outcome = MoveFolder(from, to);
        if (outcome == Outcome.Moved && !OperatingSystem.IsWindows())
        {
            FlushName(to);
        }
        return outcome;
    }

    private static Outcome MoveFolder(string from, string to)
    {
        if (OperatingSystem.IsWindows())
        {
            if (!string.Equals(Path.GetPathRoot(Path.GetFullPath(from)), Path.GetPathRoot(Path.GetFullPath(to)), StringComparison.OrdinalIgnoreCase))
            {
                return Outcome.OtherFileSystem;
            }
        }
        else
        {
            switch (Rename(from, to, NoReplace))
            {
                case 0:
                    return Outcome.Moved;
                case Exists:
                    return Outcome.NameTaken;
                case OtherFileSystem:
                    return Outcome.OtherFileSystem;
            }
        }
        try
        {
            Directory.Move(from, to);
            return Outcome.Moved;
        }
        catch (IOException) when (Directory.Exists(from) && IsTaken(to))
        {
            return Outcome.NameTaken;
        }
        catch (IOException ex) when (ex.HResult == NotSameDevice)
        {
            // A disk mounted in a folder of another
            return Outcome.OtherFileSystem;
        }
    }

    /// <summary>
    /// Renames the file <paramref name="from"/> to <paramref name="to"/>, in one step for everyone who looks, replacing the
    /// one that's there only when asked to, also one that came just now.
    /// </summary>
    internal static Outcome Move(string from, string to, bool replace)
    {
        if (OperatingSystem.IsWindows() && !string.Equals(Path.GetPathRoot(Path.GetFullPath(from)), Path.GetPathRoot(Path.GetFullPath(to)), StringComparison.OrdinalIgnoreCase))
        {
            // Where .NET's move would copy it, under its new name before it's whole
            return Outcome.OtherFileSystem;
        }
        if (replace)
        {
            // As above, so not .NET's move, unless the system has no such call
            switch (OperatingSystem.IsWindows() ? -1 : Rename(from, to, flags: 0))
            {
                case 0:
                    return Outcome.Moved;
                case OtherFileSystem:
                    return Outcome.OtherFileSystem;
            }
            File.Move(from, to, overwrite: true);
            return Outcome.Moved;
        }
        if (OperatingSystem.IsWindows())
        {
            try
            {
                File.Move(from, to);
                return Outcome.Moved;
            }
            catch (IOException) when (File.Exists(from) && IsTaken(to))
            {
                return Outcome.NameTaken;
            }
        }

        switch (Rename(from, to, NoReplace))
        {
            case 0:
                return Outcome.Moved;
            case Exists:
                return Outcome.NameTaken;
            case OtherFileSystem:
                return Outcome.OtherFileSystem;
        }
        if (!File.Exists(from))
        {
            throw new FileNotFoundException($"There's no file '{from}'", from);
        }
        return MoveByLinking(from, to) ?? MoveByClaiming(from, to);
    }

    /// <summary>
    /// Gives a file its new name beside its old one, which only succeeds where nothing has it, and then takes the old one
    /// away: for a file system that can't rename without replacing, such as NFS.
    /// </summary>
    /// <returns><c>null</c> where the file system has no such links either</returns>
    internal static Outcome? MoveByLinking(string from, string to)
    {
        try
        {
            if (Link(Bytes(from), Bytes(to)) != 0)
            {
                return Marshal.GetLastWin32Error() == Exists ? Outcome.NameTaken : null;
            }
        }
        catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException)
        {
            return null;
        }
        try
        {
            File.Delete(from);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // It has its new name, whatever else it's called
        }
        return Outcome.Moved;
    }

    /// <summary>
    /// Renames where nothing better works, such as on FAT: whoever makes the name first has it, and then replaces what it
    /// made. Until then an empty file has the name.
    /// </summary>
    internal static Outcome MoveByClaiming(string from, string to)
    {
        try
        {
            using (new FileStream(to, FileMode.CreateNew, FileAccess.Write))
            {
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && IsTaken(to))
        {
            return Outcome.NameTaken;
        }
        try
        {
            File.Move(from, to, overwrite: true);
            return Outcome.Moved;
        }
        catch (Exception)
        {
            // Not one that someone else put there meanwhile
            if (new FileInfo(to) is { Exists: true, Length: 0 })
            {
                File.Delete(to);
            }
            throw;
        }
    }

    /// <summary>
    /// Puts the name a file was given on the disk, as far as the system can: without it, a file that was renamed right
    /// before a power cut has its old name after.
    /// </summary>
    private static void FlushName(string path)
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                using var file = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
                file.Flush(flushToDisk: true);
                return;
            }
            var folder = Open(Bytes(Path.GetDirectoryName(path)!), CloseOnExec);
            if (folder >= 0)
            {
                _ = FSync(folder);
                _ = Close(folder);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or EntryPointNotFoundException or DllNotFoundException)
        {
            // The content is there, under its old name should the power fail this moment
        }
    }

    // The system's error, 0 for none
    private static int Rename(string from, string to, uint flags)
    {
        try
        {
            return RenameAt2(CurrentFolder, Bytes(from), CurrentFolder, Bytes(to), flags) == 0 ? 0 : Marshal.GetLastWin32Error();
        }
        catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException)
        {
            return -1;
        }
    }

    private static byte[] Bytes(string path) => Encoding.UTF8.GetBytes(path + "\0");

    [DllImport("libc", EntryPoint = "renameat2", ExactSpelling = true, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int RenameAt2(int fromFolder, byte[] from, int toFolder, byte[] to, uint flags);

    [DllImport("libc", EntryPoint = "link", ExactSpelling = true, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int Link(byte[] from, byte[] to);

    [DllImport("libc", EntryPoint = "open", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int Open(byte[] path, int flags);

    [DllImport("libc", EntryPoint = "fsync", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int FSync(int file);

    [DllImport("libc", EntryPoint = "close", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int Close(int file);
}
