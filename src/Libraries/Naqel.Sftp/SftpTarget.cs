using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Naqel.Storage;

namespace Naqel.Sftp;

/// <summary>
/// Writes a file of an <see cref="SftpStorage"/>: into a partial file of the transfer's own, in parts at their offsets,
/// which can run at once and continue where they stopped, then renamed to the file's name once it's whole.
/// </summary>
/// <remarks>
/// SSH.NET can't have a server flush a file to its disk (OpenSSH's <c>fsync</c>), so a server that loses power can lose
/// the last seconds of what it has said it wrote.
/// </remarks>
internal sealed class SftpTarget(SftpStorage storage, string path, WriteMode mode) : ITransferTarget
{
    public TargetCapabilities Capabilities { get; } = new()
    {
        ParallelParts = true,
        SplittableParts = true,
        ResumableParts = true,
        Resumable = true,
        Verifiable = true
    };

    // The partial file an attempt to open may have made before its connection broke, which the next deletes
    private string? _left;

    public async Task<ITargetSession> OpenAsync(TargetOpenRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        using var lease = await storage.LeaseAsync(cancellationToken).ConfigureAwait(false);
        var connection = lease.Connection;
        if (request.ResumeToken is { } token)
        {
            // Continue the partial file of an earlier transfer, but only one this target could have written: a
            // checkpoint mustn't make it write somewhere else
            if (!IsOwnPartialFile(token))
            {
                throw new TransferException($"The partial file '{token}' doesn't belong to this target", TransferErrorKind.NotFound, side: TransferSide.Target);
            }
            if (await connection.GetAsync(storage.FullPath(token), cancellationToken).ConfigureAwait(false) is not { IsFolder: false })
            {
                throw new TransferException($"There is no partial file '{token}' to continue", TransferErrorKind.NotFound, side: TransferSide.Target);
            }
            return new SftpSession(storage, new PartialFile(storage.Describe(), token, path, mode), request.Source);
        }

        if (_left is { } left && await connection.GetAsync(storage.FullPath(left), cancellationToken).ConfigureAwait(false) != null)
        {
            await connection.DeleteFileAsync(storage.FullPath(left), cancellationToken).ConfigureAwait(false);
        }
        await storage.MakeFoldersAsync(connection, SftpStorage.Parent(path), cancellationToken).ConfigureAwait(false);
        if (mode == WriteMode.Fail && await connection.GetAsync(storage.FullPath(path), cancellationToken).ConfigureAwait(false) != null)
        {
            throw AlreadyExists(path);
        }
        while (true)
        {
            var partial = StorageFileNames.CreatePartial(path);
            // One that's there belongs to another transfer. SFTP has no error of its own for that, so it's looked for first,
            // and creating it fails should it come meanwhile
            if (await connection.GetAsync(storage.FullPath(partial), cancellationToken).ConfigureAwait(false) == null)
            {
                _left = partial;
                using (await connection.OpenWriteAsync(storage.FullPath(partial), create: true, 0, cancellationToken).ConfigureAwait(false))
                {
                }
                _left = null;
                return new SftpSession(storage, new PartialFile(storage.Describe(), partial, path, mode), request.Source);
            }
        }
    }

    private bool IsOwnPartialFile(string token) =>
        StorageFileNames.IsPartial(token) && RelativePath.IsValid(token) &&
        // A file kept next to one that's there can be any file in the folder
        (mode == WriteMode.KeepBoth ? SftpStorage.Parent(token) == SftpStorage.Parent(path) : StorageFileNames.IsPartialOf(token, path));

    internal static TransferException AlreadyExists(string path) =>
        new($"There's a file '{path}' already", TransferErrorKind.AlreadyExists, side: TransferSide.Target);

    private sealed class SftpSession(SftpStorage storage, PartialFile file, SourceInfo source) : ITargetSession, IVerifiableSession
    {
        private const int BufferSize = 64 * 1024;

        private long _end;

        public string? ResumeToken => file.PartialPath;

        public string? Location => storage.Describe().TrimEnd('/') + "/" + file.Path;

        public IReadOnlyDictionary<string, string> Metadata => new Dictionary<string, string>
        {
            [StorageMetadata.Path] = file.Path,
            [StorageMetadata.PartialPath] = file.PartialPath
        };

        public async Task WritePartAsync(ByteRange range, Stream content, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(content);
            using var lease = await storage.LeaseAsync(cancellationToken).ConfigureAwait(false);
            var buffer = ArrayPool<byte>.Shared.Rent(BufferSize);
            var position = range.Start;
            try
            {
                // Each read is written before the next, so a part that fails has kept every byte it read, and parallel
                // parts each have a handle and a position of their own
                using var open = await lease.Connection.OpenWriteAsync(storage.FullPath(file.PartialPath), create: false, range.Start, cancellationToken).ConfigureAwait(false);
                int read;
                while ((read = await content.ReadAsync(buffer.AsMemory(), cancellationToken).ConfigureAwait(false)) > 0)
                {
                    await open.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                    await open.FlushAsync(cancellationToken).ConfigureAwait(false);
                    position += read;
                }
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }
            lock (file)
            {
                _end = Math.Max(_end, position);
            }
        }

        public async Task<Stream> OpenReadAsync(ByteRange range, CancellationToken cancellationToken) =>
            (await new SftpSource(storage, file.PartialPath, file.PartialPath).OpenReadAsync(new ReadRequest(range), cancellationToken).ConfigureAwait(false)).Content;

        public async Task CompleteAsync(CancellationToken cancellationToken)
        {
            using var lease = await storage.LeaseAsync(cancellationToken).ConfigureAwait(false);
            var connection = lease.Connection;
            async Task<bool> ExistsAsync(string path) => await connection.GetAsync(storage.FullPath(path), cancellationToken).ConfigureAwait(false) != null;

            if (await connection.GetAsync(storage.FullPath(file.PartialPath), cancellationToken).ConfigureAwait(false) is { } written &&
                file.CheckLength(written.Size, source.Length ?? _end))
            {
                using var open = await connection.OpenWriteAsync(storage.FullPath(file.PartialPath), create: false, 0, cancellationToken).ConfigureAwait(false);
                open.SetLength(source.Length ?? _end);
            }
            if (ModifiedTime.Of(source) is { } modified)
            {
                try
                {
                    await connection.SetModifiedAsync(storage.FullPath(file.PartialPath), modified, cancellationToken).ConfigureAwait(false);
                }
                catch (TransferException ex) when (!ex.IsTransient)
                {
                    // A server that doesn't allow it still has the file, and one whose partial file is gone was asked before
                }
            }
            await file.TakeNameAsync(async (path, replace) =>
            {
                if (replace)
                {
                    await ReplaceAsync(connection, path, cancellationToken).ConfigureAwait(false);
                    return true;
                }
                // A server may replace a file though it wasn't asked to, so it's looked for first. OpenSSH's never does
                if (await ExistsAsync(path).ConfigureAwait(false))
                {
                    return false;
                }
                try
                {
                    await connection.RenameAsync(storage.FullPath(file.PartialPath), storage.FullPath(path), replace: false, cancellationToken).ConfigureAwait(false);
                    return true;
                }
                catch (TransferException ex) when (ex.Kind is TransferErrorKind.Protocol or TransferErrorKind.AlreadyExists)
                {
                    // SFTP has no error of its own for a name that was taken meanwhile
                    if (await ExistsAsync(path).ConfigureAwait(false) && await ExistsAsync(file.PartialPath).ConfigureAwait(false))
                    {
                        return false;
                    }
                    throw;
                }
            }, ExistsAsync, cancellationToken).ConfigureAwait(false);
        }

        private async Task ReplaceAsync(ISftpConnection connection, string path, CancellationToken cancellationToken)
        {
            try
            {
                await connection.RenameAsync(storage.FullPath(file.PartialPath), storage.FullPath(path), replace: true, cancellationToken).ConfigureAwait(false);
            }
            catch (NotSupportedException)
            {
                // Without OpenSSH's rename, one onto a file fails, so the file goes first
                if (await connection.GetAsync(storage.FullPath(path), cancellationToken).ConfigureAwait(false) is { IsFolder: false }
                    && await SftpStorage.FindOwnAsync(connection, storage.FullPath(path), cancellationToken).ConfigureAwait(false) is { } own)
                {
                    await own.DeleteAsync(cancellationToken).ConfigureAwait(false);
                }
                await connection.RenameAsync(storage.FullPath(file.PartialPath), storage.FullPath(path), replace: false, cancellationToken).ConfigureAwait(false);
            }
        }

        public async Task AbortAsync(CancellationToken cancellationToken)
        {
            using var lease = await storage.LeaseAsync(cancellationToken).ConfigureAwait(false);
            if (await lease.Connection.GetAsync(storage.FullPath(file.PartialPath), cancellationToken).ConfigureAwait(false) != null)
            {
                await lease.Connection.DeleteFileAsync(storage.FullPath(file.PartialPath), cancellationToken).ConfigureAwait(false);
            }
        }

        // Each part opens and closes the file itself, so nothing is left open
        public ValueTask DisposeAsync() => default;
    }
}
