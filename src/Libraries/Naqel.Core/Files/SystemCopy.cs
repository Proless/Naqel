using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Naqel.Storage;

namespace Naqel.Files;

/// <summary>
/// Has the system copy a file, without its content passing through the app: files on Btrfs, XFS or ReFS then share it until
/// one changes, so nothing is copied at all, and a share copies on its server.
/// </summary>
internal static class SystemCopy
{
    // What the system copies in one go can't be stopped, so it's little enough for a slow disk
    private const int MostAtOnce = 16 * 1024 * 1024;

    private const uint Continue = 0; // PROGRESS_CONTINUE
    private const uint Cancel = 1; // PROGRESS_CANCEL

    // Positions are 64 bits only for a process that is, too
    public static bool IsSupported { get; } = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) || RuntimeInformation.IsOSPlatform(OSPlatform.Linux) && IntPtr.Size == 8;

    /// <summary>
    /// Copies a range of a file to the same place in another that's there.
    /// </summary>
    /// <param name="from">The file's full path</param>
    /// <param name="to">The other's full path</param>
    /// <param name="range">The bytes to copy, whose length is given</param>
    /// <param name="durable">Keeps what's on the disk</param>
    /// <param name="copied">Is told how many bytes were copied so far</param>
    /// <param name="cancellationToken">Stops copying</param>
    /// <returns><c>false</c> when the system can't, such as from one disk to another</returns>
    public static Task<bool> CopyAsync(string from, string to, ByteRange range, DurableWrites durable, IProgress<long> copied, CancellationToken cancellationToken) =>
        RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
            ? CopyFileAsync(from, to, range, durable, copied, cancellationToken)
            : CopyRangeAsync(from, to, range, durable, copied, cancellationToken);

    private static async Task<bool> CopyRangeAsync(string from, string to, ByteRange range, DurableWrites durable, IProgress<long> copied, CancellationToken cancellationToken)
    {
        using var source = new FileStream(from, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var target = new FileStream(to, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
        var length = range.Length!.Value;
        long done = 0;
        await durable.WriteAsync(range.Start, async written =>
        {
            while (done < length)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var most = (int)Math.Min(MostAtOnce, length - done);
                var position = range.Start + done;
                var count = await Task.Run(() => CopyRange(source, target, position, most), cancellationToken).ConfigureAwait(false);
                if (count <= 0)
                {
                    // Whatever keeps the system from it, reading and writing finds out what's wrong, if anything
                    return;
                }
                done += count;
                copied.Report(done);
                await written(count).ConfigureAwait(false);
            }
        }, token => FlushAsync(target, token), cancellationToken).ConfigureAwait(false);
        return done == length;
    }

    private static Task<bool> FlushAsync(FileStream file, CancellationToken cancellationToken) => Task.Run(() =>
    {
        file.Flush(flushToDisk: true);
        return true;
    }, cancellationToken).WaitAsync(cancellationToken);

    private static int CopyRange(FileStream source, FileStream target, long position, int count)
    {
        var (from, to) = (position, position);
        try
        {
            return (int)CopyFileRange(source.SafeFileHandle, ref from, target.SafeFileHandle, ref to, (nuint)count, 0);
        }
        catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException)
        {
            return 0;
        }
    }

    // Windows copies only whole files, but says how far it is, and can be stopped
    private static async Task<bool> CopyFileAsync(string from, string to, ByteRange range, DurableWrites durable, IProgress<long> copied, CancellationToken cancellationToken)
    {
        var root = Path.GetPathRoot(to)!;
        if (range.Start > 0 || !string.Equals(Path.GetPathRoot(from), root, StringComparison.OrdinalIgnoreCase) || !SavesCopying(root))
        {
            return false;
        }
        var length = range.Length!.Value;
        CopyProgress progress = (_, transferred, _, _, _, _, _, _, _) =>
        {
            copied.Report(Math.Min(transferred, length));
            return cancellationToken.IsCancellationRequested ? Cancel : Continue;
        };
        var stop = 0;
        var done = await Task.Run(() => CopyFileEx(from, to, progress, IntPtr.Zero, ref stop, 0), CancellationToken.None).ConfigureAwait(false);
        GC.KeepAlive(progress);
        // It takes over whether the file may be written or is hidden, too
        File.SetAttributes(to, FileAttributes.Normal);
        cancellationToken.ThrowIfCancellationRequested();
        if (!done)
        {
            return false;
        }
        using var target = new FileStream(to, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
        await durable.WriteAsync(0, async written =>
        {
            for (var left = length; left > 0; left -= int.MaxValue)
            {
                await written((int)Math.Min(left, int.MaxValue)).ConfigureAwait(false);
            }
        }, token => FlushAsync(target, token), cancellationToken).ConfigureAwait(false);
        return true;
    }

    // On any other disk Windows reads and writes all of it too, but can't go on with a copy that was stopped
    private static bool SavesCopying(string root)
    {
        if (root.StartsWith(@"\\", StringComparison.Ordinal))
        {
            return true;
        }
        try
        {
            var drive = new DriveInfo(root);
            return drive.DriveType == DriveType.Network || drive.DriveFormat == "ReFS";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return false;
        }
    }

    [DllImport("libc", EntryPoint = "copy_file_range", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern nint CopyFileRange(SafeHandle from, ref long fromPosition, SafeHandle to, ref long toPosition, nuint length, uint flags);

    private delegate uint CopyProgress(long total, long transferred, long streamSize, long streamTransferred, uint stream, uint reason, IntPtr source, IntPtr target, IntPtr data);

    [DllImport("kernel32.dll", EntryPoint = "CopyFileExW", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CopyFileEx(string from, string to, CopyProgress progress, IntPtr data, ref int stop, uint flags);
}
