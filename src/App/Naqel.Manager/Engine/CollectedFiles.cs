using System.Security.Cryptography;
using System.Text;
using Naqel.Files;
using Naqel.Plugins;

namespace Naqel.Manager;

/// <summary>
/// The files of a transfer of Naqel's own engine that it has whole in its work folder before it sends them where it goes, as that
/// takes a file only in one go: one whose upload breaks off is sent again from here, without its source. Only where the user
/// wants the work folder used whenever there's room (<see cref="ITransferFiles.PrefersWorkFolder"/>).
/// </summary>
/// <param name="files">The transfer's files</param>
/// <param name="checkpoints">Keeps how far one is, by its path in the transfer</param>
internal sealed class CollectedFiles(ITransferFiles files, Func<string, ICheckpointStore> checkpoints)
{
    /// <summary>Whether a transfer has all it moves in its work folder, so nothing it's from is needed anymore.</summary>
    public static bool HasAll(string workFolder) => File.Exists(PathIn(workFolder, ""));

    /// <summary>Whether a file is there whole, by its path in the transfer.</summary>
    public bool Has(string path) => File.Exists(PathIn(files.WorkFolder, path));

    /// <summary>A file that's there, described as its source did.</summary>
    public ITransferSource SourceOf(string path, SourceInfo about) => new CollectedSource(FileSource.At(PathIn(files.WorkFolder, path)), about);

    /// <summary>
    /// Whether a file is to be collected first: not one that's on this computer already, or that its target copies by itself or
    /// goes on with.
    /// </summary>
    public bool Wants(ITransferSource source, ITransferTarget target) =>
        files.PrefersWorkFolder && !target.Capabilities.Resumable && source is not FileSource && !(target is ICopyingTarget copying && copying.CanCopy(source));

    /// <summary>
    /// Collects a file, or goes on with that.
    /// </summary>
    /// <param name="path">The file's path in the transfer</param>
    /// <param name="length">Its length</param>
    /// <param name="transfer">Transfers it into a file of this computer, with what keeps how far it is</param>
    /// <param name="cancellationToken">Stops asking for room</param>
    /// <returns>Whether it's there; otherwise there isn't room for it, or the folder can't be used</returns>
    public async Task<bool> TryCollectAsync(string path, long length, Func<ITransferTarget, ICheckpointStore, Task> transfer, CancellationToken cancellationToken)
    {
        var file = PathIn(files.WorkFolder, path);
        var checkpoint = checkpoints(path);
        try
        {
            using var room = await files.ReserveAsync(length, cancellationToken).ConfigureAwait(false);
            if (await checkpoint.LoadAsync(cancellationToken).ConfigureAwait(false) == null)
            {
                // What was there before it was known how far it is
                Delete(path);
            }
            await transfer(FileTarget.At(file), checkpoint).ConfigureAwait(false);
            return true;
        }
        catch (TransferException ex) when (ex.Side is TransferSide.Engine or TransferSide.Target)
        {
            await checkpoint.DeleteAsync(cancellationToken).ConfigureAwait(false);
            Delete(path);
            return false;
        }
    }

    /// <summary>Deletes a file, as it's where it goes.</summary>
    public void Delete(string path)
    {
        try
        {
            Directory.Delete(FolderIn(files.WorkFolder, path), recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // It isn't there, or goes with the transfer's folder
        }
    }

    // Each in a folder of its own with what there is of it, by a name every system takes
    private static string FolderIn(string workFolder, string path) =>
        Path.Combine(workFolder, "files", path.Length == 0 ? "only" : Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(path)))[..32]);

    private static string PathIn(string workFolder, string path) => Path.Combine(FolderIn(workFolder, path), "content");

    // What's sent is called as its source had it, not as it's called here
    private sealed class CollectedSource(FileSource file, SourceInfo about) : ITransferSource
    {
        public async Task<SourceInfo> GetInfoAsync(CancellationToken cancellationToken) => Described(await file.GetInfoAsync(cancellationToken).ConfigureAwait(false));

        public async Task<SourceRead> OpenReadAsync(ReadRequest request, CancellationToken cancellationToken)
        {
            var read = await file.OpenReadAsync(request, cancellationToken).ConfigureAwait(false);
            return new SourceRead(read.Content, Described(read.Info));
        }

        private SourceInfo Described(SourceInfo info) => info with { Name = about.Name, ContentType = about.ContentType, LastModified = about.LastModified ?? info.LastModified };
    }
}
