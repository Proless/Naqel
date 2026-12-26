using System;
using System.Buffers;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Naqel.Files;
using Naqel.Storage;

namespace Naqel.Smb;

/// <summary>
/// Writes a file of an <see cref="SmbStorage"/>: into <c>name.naqel-part</c>, in parts at their offsets, which can run at
/// once, each on a connection of its own, and continue where they stopped, then renamed to the file's name once it's whole.
/// </summary>
internal sealed class SmbTarget(SmbStorage storage, string path, WriteMode mode) : ITransferTarget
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
            return new SmbSession(storage, token.Substring(0, token.Length - FileTarget.PartialExtension.Length), token, request, mode);
        }

        await storage.MakeFoldersAsync(connection, SmbStorage.Parent(path), cancellationToken).ConfigureAwait(false);
        var written = path;
        if (mode == WriteMode.Fail && await connection.GetAsync(storage.FullPath(path), cancellationToken).ConfigureAwait(false) != null)
        {
            throw SmbStorage.AlreadyExists(path);
        }
        // With both to be kept, one another transfer is writing, or goes on with later, counts as there
        if (mode == WriteMode.KeepBoth && !await IsFreeAsync(storage, connection, path, cancellationToken).ConfigureAwait(false))
        {
            written = await FreePathAsync(storage, connection, path, cancellationToken).ConfigureAwait(false);
        }
        var partial = written + FileTarget.PartialExtension;
        var file = await connection.OpenAsync(storage.FullPath(partial), SmbOpenMode.Create, cancellationToken).ConfigureAwait(false);
        await file.CloseAsync().ConfigureAwait(false);
        return new SmbSession(storage, written, partial, request, mode);
    }

    private bool IsOwnPartialFile(string token)
    {
        if (!token.EndsWith(FileTarget.PartialExtension, StringComparison.Ordinal) || !RelativePath.IsValid(token))
        {
            return false;
        }
        // A file kept next to one that's there can be any file in the folder
        return mode == WriteMode.KeepBoth
            ? SmbStorage.Parent(token) == SmbStorage.Parent(path)
            : token == path + FileTarget.PartialExtension;
    }

    // "a (1).txt", "a (2).txt", …: the first that isn't there, nor being written
    private static async Task<string> FreePathAsync(SmbStorage storage, ISmbConnection connection, string path, CancellationToken cancellationToken)
    {
        var parent = SmbStorage.Parent(path);
        var name = SmbStorage.NameOf(path);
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

    private static async Task<bool> IsFreeAsync(SmbStorage storage, ISmbConnection connection, string path, CancellationToken cancellationToken) =>
        await connection.GetAsync(storage.FullPath(path), cancellationToken).ConfigureAwait(false) == null &&
        await connection.GetAsync(storage.FullPath(path + FileTarget.PartialExtension), cancellationToken).ConfigureAwait(false) == null;

    private sealed class SmbSession(SmbStorage storage, string path, string partial, TargetOpenRequest request, WriteMode mode) : ITargetSession
    {
        private string _path = path;

        public string? ResumeToken => partial;

        public string? Location => storage.Describe().TrimEnd('/') + "/" + _path;

        public IReadOnlyDictionary<string, string> Metadata => new Dictionary<string, string> { [StorageMetadata.Path] = _path };

        public async Task WritePartAsync(ByteRange range, Stream content, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(content);
            using var lease = await storage.LeaseAsync(cancellationToken).ConfigureAwait(false);
            var file = await lease.Connection.OpenAsync(storage.FullPath(partial), SmbOpenMode.Write, cancellationToken).ConfigureAwait(false);
            var buffer = ArrayPool<byte>.Shared.Rent(request.BufferSize);
            try
            {
                // Each read is written before the next, so a part that fails has kept every byte it read
                var position = range.Start;
                int read;
                while ((read = await content.ReadAsync(buffer.AsMemory(), cancellationToken).ConfigureAwait(false)) > 0)
                {
                    await file.WriteAsync(position, buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                    position += read;
                }
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
                await file.CloseAsync().ConfigureAwait(false);
            }
        }

        public async Task CompleteAsync(CancellationToken cancellationToken)
        {
            using var lease = await storage.LeaseAsync(cancellationToken).ConfigureAwait(false);
            var connection = lease.Connection;
            if (request.Source.Length is long length)
            {
                // A partial file continued may be longer
                var file = await connection.OpenAsync(storage.FullPath(partial), SmbOpenMode.Write, cancellationToken).ConfigureAwait(false);
                try
                {
                    await file.SetLengthAsync(length, cancellationToken).ConfigureAwait(false);
                }
                finally
                {
                    await file.CloseAsync().ConfigureAwait(false);
                }
            }
            while (true)
            {
                try
                {
                    await connection.RenameAsync(storage.FullPath(partial), storage.FullPath(_path), replace: mode == WriteMode.Overwrite, cancellationToken).ConfigureAwait(false);
                    return;
                }
                catch (TransferException ex) when (ex.Kind == TransferErrorKind.AlreadyExists && mode != WriteMode.Overwrite)
                {
                    // Someone made the file while the transfer ran
                    _path = mode == WriteMode.Fail
                        ? throw SmbStorage.AlreadyExists(_path)
                        : await FreePathAsync(storage, connection, _path, cancellationToken).ConfigureAwait(false);
                }
            }
        }

        public async Task AbortAsync(CancellationToken cancellationToken)
        {
            using var lease = await storage.LeaseAsync(cancellationToken).ConfigureAwait(false);
            var full = storage.FullPath(partial);
            if (await lease.Connection.GetAsync(full, cancellationToken).ConfigureAwait(false) is { } entry)
            {
                await lease.Connection.DeleteAsync(full, entry, cancellationToken).ConfigureAwait(false);
            }
        }

        // Each part opens and closes the file itself, so nothing is left open
        public ValueTask DisposeAsync() => default;
    }
}
