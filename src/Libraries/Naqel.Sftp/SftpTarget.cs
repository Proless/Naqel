using System;
using System.Buffers;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Naqel.Files;
using Naqel.Storage;

namespace Naqel.Sftp;

/// <summary>
/// Writes a file of an <see cref="SftpStorage"/>: into <c>name.naqel-part</c>, in parts at their offsets, which can run
/// at once and continue where they stopped, then renamed to the file's name once it's whole.
/// </summary>
internal sealed class SftpTarget(SftpStorage storage, string path, WriteMode mode) : ITransferTarget
{
    public TargetCapabilities Capabilities { get; } = new()
    {
        ParallelParts = true,
        SplittableParts = true,
        ResumableParts = true,
        Resumable = true
    };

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
            return new SftpSession(storage, token.Substring(0, token.Length - FileTarget.PartialExtension.Length), token, request.Source.Length, mode);
        }

        await storage.MakeFoldersAsync(connection, SftpStorage.Parent(path), cancellationToken).ConfigureAwait(false);
        var written = path;
        if (mode == WriteMode.Fail && await connection.GetAsync(storage.FullPath(path), cancellationToken).ConfigureAwait(false) != null)
        {
            throw AlreadyExists(path);
        }
        // With both to be kept, one another transfer is writing, or goes on with later, counts as there
        if (mode == WriteMode.KeepBoth && !await IsFreeAsync(storage, connection, path, cancellationToken).ConfigureAwait(false))
        {
            written = await FreePathAsync(storage, connection, path, cancellationToken).ConfigureAwait(false);
        }
        var partial = written + FileTarget.PartialExtension;
        using (await connection.OpenWriteAsync(storage.FullPath(partial), create: true, 0, cancellationToken).ConfigureAwait(false))
        {
        }
        return new SftpSession(storage, written, partial, request.Source.Length, mode);
    }

    private bool IsOwnPartialFile(string token)
    {
        if (!token.EndsWith(FileTarget.PartialExtension, StringComparison.Ordinal) || !RelativePath.IsValid(token))
        {
            return false;
        }
        // A file kept next to one that's there can be any file in the folder
        return mode == WriteMode.KeepBoth
            ? SftpStorage.Parent(token) == SftpStorage.Parent(path)
            : token == path + FileTarget.PartialExtension;
    }

    // "a (1).txt", "a (2).txt", …: the first that isn't there, nor being written
    private static async Task<string> FreePathAsync(SftpStorage storage, ISftpConnection connection, string path, CancellationToken cancellationToken)
    {
        var parent = SftpStorage.Parent(path);
        var name = SftpStorage.NameOf(path);
        var dot = name.LastIndexOf('.');
        var (stem, extension) = dot > 0 ? (name.Substring(0, dot), name.Substring(dot)) : (name, "");
        for (var number = 1; ; number++)
        {
            var candidate = RelativePath.Combine(parent, $"{stem} ({number.ToString(CultureInfo.InvariantCulture)}){extension}");
            if (await IsFreeAsync(storage, connection, candidate, cancellationToken).ConfigureAwait(false))
            {
                return candidate;
            }
        }
    }

    private static async Task<bool> IsFreeAsync(SftpStorage storage, ISftpConnection connection, string path, CancellationToken cancellationToken) =>
        await connection.GetAsync(storage.FullPath(path), cancellationToken).ConfigureAwait(false) == null &&
        await connection.GetAsync(storage.FullPath(path + FileTarget.PartialExtension), cancellationToken).ConfigureAwait(false) == null;

    internal static TransferException AlreadyExists(string path) =>
        new($"There's a file '{path}' already", TransferErrorKind.AlreadyExists, side: TransferSide.Target);

    private sealed class SftpSession(SftpStorage storage, string path, string partial, long? length, WriteMode mode) : ITargetSession
    {
        private const int BufferSize = 64 * 1024;

        private string _path = path;

        public string? ResumeToken => partial;

        public string? Location => storage.Describe().TrimEnd('/') + "/" + _path;

        public IReadOnlyDictionary<string, string> Metadata => new Dictionary<string, string> { [StorageMetadata.Path] = _path };

        public async Task WritePartAsync(ByteRange range, Stream content, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(content);
            using var lease = await storage.LeaseAsync(cancellationToken).ConfigureAwait(false);
            var buffer = ArrayPool<byte>.Shared.Rent(BufferSize);
            try
            {
                // Each read is written before the next, so a part that fails has kept every byte it read, and parallel
                // parts each have a handle and a position of their own
                using var file = await lease.Connection.OpenWriteAsync(storage.FullPath(partial), create: false, range.Start, cancellationToken).ConfigureAwait(false);
                int read;
                while ((read = await content.ReadAsync(buffer.AsMemory(), cancellationToken).ConfigureAwait(false)) > 0)
                {
                    await file.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                    await file.FlushAsync(cancellationToken).ConfigureAwait(false);
                }
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }
        }

        public async Task CompleteAsync(CancellationToken cancellationToken)
        {
            using var lease = await storage.LeaseAsync(cancellationToken).ConfigureAwait(false);
            var connection = lease.Connection;
            var written = await connection.GetAsync(storage.FullPath(partial), cancellationToken).ConfigureAwait(false)
                ?? throw new TransferException($"The partial file '{partial}' is gone", TransferErrorKind.NotFound, side: TransferSide.Target);
            if (length is long whole && written.Size != whole)
            {
                using var file = await connection.OpenWriteAsync(storage.FullPath(partial), create: false, 0, cancellationToken).ConfigureAwait(false);
                file.SetLength(whole);
            }
            // Someone made the file while the transfer ran
            if (mode != WriteMode.Overwrite && await connection.GetAsync(storage.FullPath(_path), cancellationToken).ConfigureAwait(false) != null)
            {
                _path = mode == WriteMode.Fail
                    ? throw AlreadyExists(_path)
                    : await FreePathAsync(storage, connection, _path, cancellationToken).ConfigureAwait(false);
            }
            try
            {
                await connection.RenameAsync(storage.FullPath(partial), storage.FullPath(_path), replace: true, cancellationToken).ConfigureAwait(false);
            }
            catch (NotSupportedException)
            {
                // Without OpenSSH's rename, one onto a file fails, so the file goes first
                if (await connection.GetAsync(storage.FullPath(_path), cancellationToken).ConfigureAwait(false) is { IsFolder: false })
                {
                    await connection.DeleteFileAsync(storage.FullPath(_path), cancellationToken).ConfigureAwait(false);
                }
                await connection.RenameAsync(storage.FullPath(partial), storage.FullPath(_path), replace: false, cancellationToken).ConfigureAwait(false);
            }
        }

        public async Task AbortAsync(CancellationToken cancellationToken)
        {
            using var lease = await storage.LeaseAsync(cancellationToken).ConfigureAwait(false);
            if (await lease.Connection.GetAsync(storage.FullPath(partial), cancellationToken).ConfigureAwait(false) != null)
            {
                await lease.Connection.DeleteFileAsync(storage.FullPath(partial), cancellationToken).ConfigureAwait(false);
            }
        }

        // Each part opens and closes the file itself, so nothing is left open
        public ValueTask DisposeAsync() => default;
    }
}
