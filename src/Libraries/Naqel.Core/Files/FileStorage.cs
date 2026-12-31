using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Naqel.Storage;

namespace Naqel.Files;

/// <summary>
/// A local folder as a storage, such as a downloads folder or a network share the OS has mounted. Paths stay inside
/// the folder.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>Paths ignore case on Windows, as its file systems usually do, and keep it elsewhere.</item>
/// <item>Files a transfer is still writing (<see cref="StorageFileNames.IsPartial"/>) and checkpoints
/// (<see cref="FileCheckpointStore.Extension"/>) aren't listed, since they aren't content.</item>
/// <item>Written names are made safe for every OS, as <see cref="FileTarget.InDirectory"/> does.</item>
/// </list>
/// </remarks>
public sealed class FileStorage : IStorage, IStorageDelete, IStorageMove, IStorageFolders, IStorageRandomAccess, IStorageDetails, ILocalStorage
{
    private static readonly bool IgnoresCase = RuntimeInformation.IsOSPlatform(OSPlatform.Windows);

    /// <summary>
    /// The folder <paramref name="root"/> as a storage. It needn't exist yet; writing creates it.
    /// </summary>
    public FileStorage(string root)
    {
        ArgumentNullException.ThrowIfNull(root);
        if (root.Length == 0)
        {
            throw new ArgumentException("A storage needs a folder", nameof(root));
        }
        Root = Path.GetFullPath(root);
    }

    /// <summary>
    /// The folder, as a full path.
    /// </summary>
    public string Root { get; }

    /// <inheritdoc />
    public StorageCapabilities Capabilities { get; } = new() { IgnoresCase = IgnoresCase, KeepsModified = true };

    /// <inheritdoc />
    /// <remarks>
    /// The room on the file system the folder is on, or would be on once it's made, and which that is, as far
    /// as the system can say. A network share whose server doesn't answer can keep it waiting forever, so it's asked on a
    /// thread of its own, which can't be stopped once it asks.
    /// </remarks>
    public Task<StorageDetails> GetDetailsAsync(CancellationToken cancellationToken) => Task.Factory.StartNew(() =>
    {
        // The folder, or the nearest folder above it that's there
        var folder = new DirectoryInfo(Root);
        while (folder is { Exists: false })
        {
            folder = folder.Parent;
        }
        return (folder == null ? new StorageDetails() : FileSystems.DetailsOf(folder.FullName)) with { Path = Root };
    }, cancellationToken, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    /// <inheritdoc />
    public Task<StorageItem?> GetAsync(string path, CancellationToken cancellationToken)
    {
        try
        {
            return Task.FromResult(Find(RelativePath.Split(path)));
        }
        catch (Exception ex) when (FileErrors.Map(ex, TransferSide.Source) is { } error)
        {
            throw error;
        }
    }

    /// <inheritdoc />
    public async IAsyncEnumerable<StorageItem> ListAsync(string folder, bool recursive, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var found = await GetAsync(folder, cancellationToken).ConfigureAwait(false);
        if (found is not { IsFolder: true })
        {
            throw new TransferException($"There's no folder '{folder}' in {Root}", TransferErrorKind.NotFound, side: TransferSide.Source);
        }

        // Depth first, in name order, so a listing comes out the same each time: a folder comes right before what's in it
        var pending = new Stack<(FileSystemInfo Entry, string Path)>();
        PushChildren(pending, new DirectoryInfo(FullPath(found.Path)), found.Path);
        while (pending.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (entry, path) = pending.Pop();
            if (entry is DirectoryInfo subfolder)
            {
                yield return Folder(subfolder, path);
                if (recursive)
                {
                    PushChildren(pending, subfolder, path);
                }
            }
            else if (entry is FileInfo file && !IsInProgress(file))
            {
                yield return Describe(file, path);
            }
        }
    }

    private static void PushChildren(Stack<(FileSystemInfo Entry, string Path)> pending, DirectoryInfo directory, string path)
    {
        List<FileSystemInfo> entries;
        try
        {
            entries = [.. directory.EnumerateFileSystemInfos().OrderBy(entry => entry.Name, StringComparer.Ordinal)];
        }
        catch (Exception ex) when (FileErrors.Map(ex, TransferSide.Source) is { } error)
        {
            throw error;
        }
        // Pushed last to first, so the first comes out first
        for (var i = entries.Count - 1; i >= 0; i--)
        {
            pending.Push((entries[i], RelativePath.Combine(path, entries[i].Name)));
        }
    }

    /// <inheritdoc />
    public ITransferSource OpenRead(StorageItem file)
    {
        ArgumentNullException.ThrowIfNull(file);
        return FileSource.At(FullPath(file.Path));
    }

    /// <inheritdoc />
    public ITransferTarget OpenWrite(string path, WriteMode mode, SourceInfo? info)
    {
        var conflict = mode switch
        {
            WriteMode.Fail => FileConflict.Fail,
            WriteMode.KeepBoth => FileConflict.KeepBoth,
            _ => FileConflict.Overwrite
        };
        return FileTarget.At(WritePath(path), conflict).ReportingStoragePath(PathOf);
    }

    /// <inheritdoc />
    public Task DeleteAsync(StorageItem item, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(item);
        var full = FullPath(item.Path);
        if (full == Root)
        {
            throw new TransferException("The storage's own folder can't be deleted", TransferErrorKind.Unsupported, side: TransferSide.Target);
        }
        try
        {
            if (File.Exists(full))
            {
                File.Delete(full);
            }
            else if (Directory.Exists(full))
            {
                Directory.Delete(full, recursive: true);
            }
        }
        catch (Exception ex) when (FileErrors.Map(ex, TransferSide.Target) is { } error)
        {
            throw error;
        }
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public async Task<StorageItem> MoveAsync(StorageItem item, string path, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(item);
        var (from, to, moved) = Prepare(item, path);
        try
        {
            if (item.IsFolder)
            {
                if (await AtomicFile.MoveFolderAsync(from, to, cancellationToken).ConfigureAwait(false) is var outcome and not AtomicFile.Outcome.Moved)
                {
                    throw outcome == AtomicFile.Outcome.NameTaken ? Taken(path)
                        : new TransferException($"The folder '{item.Path}' can't be moved to another disk at once", TransferErrorKind.Unsupported, side: TransferSide.Target);
                }
            }
            else
            {
                switch (await AtomicFile.TakeNameAsync(from, to, replace: false, cancellationToken).ConfigureAwait(false))
                {
                    case AtomicFile.Outcome.NameTaken:
                        throw Taken(path);
                    case AtomicFile.Outcome.OtherFileSystem:
                        // Such as a disk mounted on a folder in this one
                        await CopyFileAsync(from, to, path, cancellationToken).ConfigureAwait(false);
                        File.Delete(from);
                        break;
                }
            }
        }
        catch (Exception ex) when (FileErrors.Map(ex, TransferSide.Target) is { } error)
        {
            throw error;
        }
        return Find(RelativePath.Split(moved))!;
    }

    /// <inheritdoc />
    public async Task<StorageItem?> TryMoveFromAsync(IStorage from, StorageItem item, string path, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (from is not FileStorage folder)
        {
            return null;
        }
        var (source, to, moved) = folder.Prepare(item, path, into: this);
        try
        {
            switch (item.IsFolder
                ? await AtomicFile.MoveFolderAsync(source, to, cancellationToken).ConfigureAwait(false)
                : await AtomicFile.TakeNameAsync(source, to, replace: false, cancellationToken).ConfigureAwait(false))
            {
                case AtomicFile.Outcome.NameTaken:
                    throw Taken(path);
                case AtomicFile.Outcome.OtherFileSystem:
                    return null;
            }
        }
        catch (Exception ex) when (FileErrors.Map(ex, TransferSide.Target) is { } error)
        {
            throw error;
        }
        return Find(RelativePath.Split(moved))!;
    }

    /// <summary>
    /// Takes a whole file of this computer into the storage, such as one another program made, by renaming it, so nothing is
    /// copied however large it is, and it's there whole or not at all.
    /// </summary>
    /// <param name="file">The file's full path, where it isn't after that</param>
    /// <param name="path">Where it goes in the storage, whose folders are made for it</param>
    /// <param name="mode">What to do when a file is there already</param>
    /// <param name="cancellationToken">Stops waiting for another that takes the same name</param>
    /// <returns>The file in the storage, under the name it got, or <c>null</c> where it's on another file system, from which
    /// its content has to be copied (<see cref="OpenWrite"/>); it's still where it was then</returns>
    /// <exception cref="TransferException">A file is there that isn't to be replaced, or a folder
    /// (<see cref="TransferErrorKind.AlreadyExists"/>), or it can't be moved</exception>
    public async Task<StorageItem?> TryMoveInAsync(string file, string path, WriteMode mode, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(file);
        var wanted = WritePath(path);
        var full = wanted;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(wanted)!);
            if (mode == WriteMode.Overwrite && Directory.Exists(wanted))
            {
                throw Taken(path);
            }
            // On the disk before it has its name, as a file written is
            using (var content = new FileStream(file, FileMode.Open, FileAccess.Write))
            {
                content.Flush(flushToDisk: true);
            }
            for (var number = 1; ; number++)
            {
                switch (await AtomicFile.TakeNameAsync(file, full, replace: mode == WriteMode.Overwrite, cancellationToken).ConfigureAwait(false))
                {
                    case AtomicFile.Outcome.Moved:
                        return Find(RelativePath.Split(PathOf(full)))!;
                    case AtomicFile.Outcome.OtherFileSystem:
                        return null;
                    case AtomicFile.Outcome.NameTaken when mode == WriteMode.Fail:
                        throw Taken(path);
                }
                full = Path.Combine(Path.GetDirectoryName(wanted)!, StorageFileNames.WithNumber(Path.GetFileName(wanted), number));
            }
        }
        catch (Exception ex) when (FileErrors.Map(ex, TransferSide.Target) is { } error)
        {
            throw error;
        }
    }

    /// <inheritdoc />
    public Task<StorageItem> CreateFolderAsync(string path, CancellationToken cancellationToken)
    {
        var full = WritePath(path);
        if (File.Exists(full) || Directory.Exists(full))
        {
            throw Taken(path);
        }
        try
        {
            Directory.CreateDirectory(full);
        }
        catch (Exception ex) when (FileErrors.Map(ex, TransferSide.Target) is { } error)
        {
            throw error;
        }
        return Task.FromResult(Find(RelativePath.Split(PathOf(full)))!);
    }

    /// <inheritdoc />
    /// <remarks>
    /// A link to a folder elsewhere stays, whatever is in it.
    /// </remarks>
    public Task<bool> DeleteEmptyFolderAsync(string path, CancellationToken cancellationToken)
    {
        var full = FullPath(path);
        if (full == Root)
        {
            return Task.FromResult(false);
        }
        if (!Directory.Exists(full) && !File.Exists(full))
        {
            // As it was made, under a name every OS takes
            full = WritePath(path);
        }
        try
        {
            if (!Directory.Exists(full))
            {
                return Task.FromResult(!File.Exists(full));
            }
            if ((File.GetAttributes(full) & FileAttributes.ReparsePoint) != 0 || Directory.EnumerateFileSystemEntries(full).Any())
            {
                return Task.FromResult(false);
            }
            // Never with what's in it, should something have come into it just now
            Directory.Delete(full, recursive: false);
        }
        catch (Exception ex) when (FileErrors.Map(ex, TransferSide.Target) is { } error)
        {
            throw error;
        }
        return Task.FromResult(true);
    }

    // Whole before it has its name, as a file written is
    private static async Task CopyFileAsync(string from, string to, string path, CancellationToken cancellationToken)
    {
        var partial = Path.Combine(Path.GetDirectoryName(to)!, StorageFileNames.CreatePartial(Path.GetFileName(to)));
        try
        {
            File.Copy(from, partial, overwrite: false);
            using (var file = new FileStream(partial, FileMode.Open, FileAccess.Write))
            {
                file.Flush(flushToDisk: true);
            }
            if (await AtomicFile.TakeNameAsync(partial, to, replace: false, cancellationToken).ConfigureAwait(false) != AtomicFile.Outcome.Moved)
            {
                throw Taken(path);
            }
        }
        catch (Exception)
        {
            File.Delete(partial);
            throw;
        }
    }

    /// <inheritdoc />
    public string LocalPathOf(string path) => FullPath(path);

    /// <inheritdoc />
    public Task<IStorageFile> OpenAsync(string path, bool write, CancellationToken cancellationToken)
    {
        var full = FullPath(path);
        if (!File.Exists(full))
        {
            // As it was made, or is, under a name every OS takes
            full = WritePath(path);
        }
        try
        {
            return Task.FromResult<IStorageFile>(new LocalFile(full, write));
        }
        catch (Exception ex) when (FileErrors.Map(ex, write ? TransferSide.Target : TransferSide.Source) is { } error)
        {
            throw error;
        }
    }

    private static TransferException Taken(string path) =>
        new($"Something is at '{path}' already", TransferErrorKind.AlreadyExists, side: TransferSide.Target);

    private static bool IsInProgress(FileInfo file) =>
        StorageFileNames.IsPartial(file.Name) ||
        file.Name.EndsWith(FileCheckpointStore.Extension, StringComparison.OrdinalIgnoreCase);

    // The item at the path, with the case it has on disk
    private StorageItem? Find(IReadOnlyList<string> segments)
    {
        if (!Directory.Exists(Root))
        {
            return null;
        }
        var directory = new DirectoryInfo(Root);
        var path = "";
        for (var i = 0; i < segments.Count; i++)
        {
            var entry = Entry(directory, segments[i]);
            if (entry == null)
            {
                return null;
            }
            path = RelativePath.Combine(path, entry.Name);
            if (entry is FileInfo file)
            {
                return i == segments.Count - 1 && !IsInProgress(file) ? Describe(file, path) : null;
            }
            directory = (DirectoryInfo)entry;
        }
        return Folder(directory, path);
    }

    private static FileSystemInfo? Entry(DirectoryInfo directory, string name)
    {
        if (!IgnoresCase)
        {
            var exact = Path.Combine(directory.FullName, name);
            return File.Exists(exact) ? new FileInfo(exact) : Directory.Exists(exact) ? new DirectoryInfo(exact) : null;
        }
        // The name as the file system keeps it, whatever case it was asked in
        return directory.EnumerateFileSystemInfos().FirstOrDefault(entry => string.Equals(entry.Name, name, StringComparison.OrdinalIgnoreCase));
    }

    private (string From, string To, string Path) Prepare(StorageItem item, string path, FileStorage? into = null)
    {
        into ??= this;
        var from = FullPath(item.Path);
        if (from == Root)
        {
            throw new TransferException("The storage's own folder can't be moved", TransferErrorKind.Unsupported, side: TransferSide.Target);
        }
        var to = into.WritePath(path);
        if (File.Exists(to) || Directory.Exists(to))
        {
            throw Taken(path);
        }
        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
        return (from, to, into.PathOf(to));
    }

    // The storage's path of a full path in its folder
    private string PathOf(string full) =>
        string.Join("/", full.Substring(Root.Length).Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Where(segment => segment.Length > 0));

    private string FullPath(string path) => RelativePath.Split(path).Aggregate(Root, Path.Combine);

    // Names written to disk are made safe on every OS; RelativePath already keeps them inside the folder
    private string WritePath(string path)
    {
        var segments = RelativePath.Split(path);
        if (segments.Count == 0)
        {
            throw new TransferException("The storage's own folder can't be written as a file", TransferErrorKind.Unsupported, side: TransferSide.Target);
        }
        return segments.Select(segment => FileNames.ToSafeName(segment) ?? "_").Aggregate(Root, Path.Combine);
    }

    private static StorageItem Describe(FileInfo file, string path) => new(path, file.Name, IsFolder: false)
    {
        Size = file.Length,
        Modified = new DateTimeOffset(file.LastWriteTimeUtc, TimeSpan.Zero),
        Version = FileSource.VersionOf(file)
    };

    private static StorageItem Folder(DirectoryInfo directory, string path) =>
        new(path, directory.Name, IsFolder: true)
        {
            Modified = new DateTimeOffset(directory.LastWriteTimeUtc, TimeSpan.Zero)
        };
}
