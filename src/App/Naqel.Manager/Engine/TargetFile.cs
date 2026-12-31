using Naqel.Files;
using Naqel.Storage;

namespace Naqel.Manager;

/// <summary>
/// The file a target writes, in a storage or a folder of the computer: which one it is, whatever destination leads to it, and
/// the ones beside it that can be written instead.
/// </summary>
/// <param name="path">Its path in the storage, or on the computer</param>
/// <param name="mode">What its target does when it's there already</param>
internal abstract class TargetFile(string path, WriteMode mode)
{
    public string Path => path;

    public WriteMode Mode => mode;

    /// <summary>Its name, for the user.</summary>
    public string Name => path[(path.LastIndexOfAny(['/', System.IO.Path.DirectorySeparatorChar]) + 1)..];

    /// <summary>The file <paramref name="target"/> writes, or <c>null</c> for a target that's no file, such as a link to upload to.</summary>
    /// <param name="target">What a transfer's destination resolved to</param>
    /// <param name="destination">That destination</param>
    /// <param name="about">What's known of the content</param>
    public static TargetFile? Of(ITransferTarget target, Uri destination, SourceInfo about) => target switch
    {
        StorageTarget stored => new InStorage(stored, destination, about),
        FileTarget local => new OnDisk(local, about),
        _ => null
    };

    /// <summary>What's the same for everyone who writes the file at <paramref name="path"/>, beside this one or this one.</summary>
    public abstract string KeyOf(string path);

    /// <summary>The path beside this file's that keeps both, as <c>report (1).pdf</c>.</summary>
    public abstract string Numbered(int number);

    /// <summary>The file or folder that's there now, or <c>null</c> for nothing.</summary>
    public abstract Task<StorageItem?> FindAsync(CancellationToken cancellationToken);

    /// <summary>Whether a file there has the time of its source, rather than when it was written.</summary>
    public abstract bool KeepsModified { get; }

    /// <summary>Whether something is at <paramref name="path"/>.</summary>
    public abstract Task<bool> ExistsAsync(string path, CancellationToken cancellationToken);

    /// <summary>A target that writes the file at <paramref name="path"/> the way this one's does.</summary>
    public abstract ITransferTarget TargetAt(string path);

    private static string KeyOnDisk(string path) => OperatingSystem.IsWindows() ? System.IO.Path.GetFullPath(path).ToUpperInvariant() : System.IO.Path.GetFullPath(path);

    private sealed class InStorage(StorageTarget target, Uri destination, SourceInfo about) : TargetFile(target.Path, target.Mode)
    {
        public override string KeyOf(string path) => target.Storage switch
        {
            // Two locations can be in the same folder, and so can one and a folder of the computer
            FileStorage folder => KeyOnDisk(System.IO.Path.Combine(folder.Root, path)),
            var storage => $"{destination.GetLeftPart(UriPartial.Authority)}/{(storage.Capabilities.IgnoresCase ? path.ToUpperInvariant() : path)}"
        };

        public override string Numbered(int number) => StorageFileNames.WithNumber(Path, number);

        public override bool KeepsModified => target.Storage.Capabilities.KeepsModified;

        // By its name, or by the one it has where its storage doesn't take that
        public override async Task<StorageItem?> FindAsync(CancellationToken cancellationToken) =>
            await target.Storage.GetAsync(Path, cancellationToken).ConfigureAwait(false)
            ?? (TransferFiles.SafePathOf(Path) is { } safe && safe != Path ? await target.Storage.GetAsync(safe, cancellationToken).ConfigureAwait(false) : null);

        public override async Task<bool> ExistsAsync(string path, CancellationToken cancellationToken) =>
            await target.Storage.GetAsync(path, cancellationToken).ConfigureAwait(false) != null;

        public override ITransferTarget TargetAt(string path) => new StorageTarget(target.Storage, path, Mode, target.Storage.OpenWrite(path, Mode, about));
    }

    private sealed class OnDisk(FileTarget target, SourceInfo about) : TargetFile(target.PathOf(about), ModeOf(target.Conflict))
    {
        public override string KeyOf(string path) => KeyOnDisk(path);

        public override string Numbered(int number) =>
            System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Path)!, StorageFileNames.WithNumber(System.IO.Path.GetFileName(Path), number));

        public override bool KeepsModified => true;

        public override Task<StorageItem?> FindAsync(CancellationToken cancellationToken)
        {
            var file = new FileInfo(Path);
            return Task.FromResult(file.Exists ? new StorageItem(Path, Name, IsFolder: false) { Size = file.Length, Modified = new DateTimeOffset(file.LastWriteTimeUtc, TimeSpan.Zero) }
                : Directory.Exists(Path) ? new StorageItem(Path, Name, IsFolder: true) : null);
        }

        public override Task<bool> ExistsAsync(string path, CancellationToken cancellationToken) => Task.FromResult(System.IO.Path.Exists(path));

        public override ITransferTarget TargetAt(string path) => FileTarget.At(path, target.Conflict);

        private static WriteMode ModeOf(FileConflict conflict) => conflict switch
        {
            FileConflict.Fail => WriteMode.Fail,
            FileConflict.KeepBoth => WriteMode.KeepBoth,
            _ => WriteMode.Overwrite
        };
    }
}
