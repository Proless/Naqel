using System;
using System.IO;
using System.Runtime.InteropServices;

namespace Naqel.Files;

/// <summary>
/// Has the system forget what it keeps in memory of a file, so reading that says what the disk has, or the server a share is
/// on, rather than what was just written.
/// </summary>
internal static class SystemCache
{
    private const int DontNeed = 4; // POSIX_FADV_DONTNEED

    /// <summary>
    /// Forgets a range of a file that was flushed, where the system can: Linux does; Windows keeps it.
    /// </summary>
    public static void Forget(FileStream file, ByteRange range)
    {
        // Positions are 64 bits only for a process that is, too
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Linux) || IntPtr.Size != 8)
        {
            return;
        }
        try
        {
            _ = Advise(file.SafeFileHandle.DangerousGetHandle().ToInt32(), range.Start, range.Length ?? 0, DontNeed);
        }
        catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException)
        {
            // It's read from wherever the system has it then
        }
    }

    [DllImport("libc", EntryPoint = "posix_fadvise", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int Advise(int file, long offset, long length, int advice);
}
