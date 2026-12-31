using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Naqel.Storage;

namespace Naqel.Smb;

/// <summary>
/// Writes a file of an <see cref="SmbStorage"/>: into a partial file of the transfer's own, in parts at their offsets, which
/// can run at once, each on a connection of its own, and continue where they stopped, then renamed to the file's name once
/// it's whole.
/// </summary>
/// <remarks>
/// A part has the server flush what it wrote over the connection it wrote it on, so a server that restarted since makes the
/// flush fail instead of losing content without a word.
/// </remarks>
internal sealed class SmbTarget(SmbStorage storage, string path, WriteMode mode) : ICopyingTarget
{
    public bool CanCopy(ITransferSource source) => source is SmbSource from && storage.SharesServerWith(from.Storage);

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
            await storage.LearnToFlushAsync(connection, token, cancellationToken).ConfigureAwait(false);
            return new SmbSession(storage, new PartialFile(storage.Describe(), token, path, mode), request);
        }

        if (_left is { } left && await connection.GetAsync(storage.FullPath(left), cancellationToken).ConfigureAwait(false) is { } entry)
        {
            await connection.DeleteAsync(storage.FullPath(left), entry, cancellationToken).ConfigureAwait(false);
        }
        await storage.MakeFoldersAsync(connection, SmbStorage.Parent(path), cancellationToken).ConfigureAwait(false);
        if (mode == WriteMode.Fail && await connection.GetAsync(storage.FullPath(path), cancellationToken).ConfigureAwait(false) != null)
        {
            throw SmbStorage.AlreadyExists(path);
        }
        while (true)
        {
            var partial = StorageFileNames.CreatePartial(path);
            _left = partial;
            try
            {
                var made = await connection.OpenAsync(storage.FullPath(partial), SmbOpenMode.Create, cancellationToken).ConfigureAwait(false);
                await made.CloseAsync().ConfigureAwait(false);
            }
            catch (TransferException ex) when (ex.Kind == TransferErrorKind.AlreadyExists)
            {
                // It belongs to another transfer
                _left = null;
                continue;
            }
            await storage.LearnToFlushAsync(connection, partial, cancellationToken).ConfigureAwait(false);
            _left = null;
            return new SmbSession(storage, new PartialFile(storage.Describe(), partial, path, mode), request);
        }
    }

    private bool IsOwnPartialFile(string token) =>
        StorageFileNames.IsPartial(token) && RelativePath.IsValid(token) &&
        // A file kept next to one that's there can be any file in the folder
        (mode == WriteMode.KeepBoth
            ? string.Equals(SmbStorage.Parent(token), SmbStorage.Parent(path), StringComparison.OrdinalIgnoreCase)
            : StorageFileNames.IsPartialOf(token, path, ignoreCase: true));

    private sealed class SmbSession(SmbStorage storage, PartialFile file, TargetOpenRequest request) : ITargetSession, IDurableSession, IVerifiableSession, ICopyingSession
    {
        private readonly DurableWrites _durable = new(storage.FlushInterval);

        public string? ResumeToken => file.PartialPath;

        public string? Location => storage.Describe().TrimEnd('/') + "/" + file.Path;

        public IReadOnlyDictionary<string, string> Metadata => new Dictionary<string, string>
        {
            [StorageMetadata.Path] = file.Path,
            [StorageMetadata.PartialPath] = file.PartialPath
        };

        public long DurableFrom(long position) => _durable.LengthFrom(position);

        public async Task WritePartAsync(ByteRange range, Stream content, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(content);
            using var lease = await storage.LeaseAsync(cancellationToken).ConfigureAwait(false);
            var open = await lease.Connection.OpenAsync(storage.FullPath(file.PartialPath), SmbOpenMode.Write, cancellationToken).ConfigureAwait(false);
            var buffer = ArrayPool<byte>.Shared.Rent(request.BufferSize);
            try
            {
                await _durable.WriteAsync(range.Start, async written =>
                {
                    // Each read is written before the next, so a part that fails has written every byte it read
                    var position = range.Start;
                    int read;
                    while ((read = await content.ReadAsync(buffer.AsMemory(), cancellationToken).ConfigureAwait(false)) > 0)
                    {
                        await open.WriteAsync(position, buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                        position += read;
                        await written(read).ConfigureAwait(false);
                    }
                }, token => FlushAsync(open, token), cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
                await open.CloseAsync().ConfigureAwait(false);
            }
        }

        // In several requests on one connection, each of which the server answers soon
        public async Task<bool> CopyAsync(ITransferSource source, ByteRange range, IProgress<long> copied, CancellationToken cancellationToken)
        {
            if (source is not SmbSource from)
            {
                return false;
            }
            using var lease = await storage.LeaseAsync(cancellationToken).ConfigureAwait(false);
            var connection = lease.Connection;
            ISmbFile? read = null, open = null;
            try
            {
                read = await connection.OpenInShareAsync(from.Storage.Options.Share, from.Storage.FullPath(from.Path), cancellationToken).ConfigureAwait(false);
                open = await connection.OpenAsync(storage.FullPath(file.PartialPath), SmbOpenMode.Write, cancellationToken).ConfigureAwait(false);
                var length = range.Length!.Value;
                long done = 0;
                await _durable.WriteAsync(range.Start, async written =>
                {
                    int count;
                    while (done < length && (count = await open.CopyAsync(read, range.Start + done, (int)Math.Min(int.MaxValue, length - done), cancellationToken).ConfigureAwait(false)) > 0)
                    {
                        done += count;
                        copied.Report(done);
                        await written(count).ConfigureAwait(false);
                    }
                }, token => FlushAsync(open, token), cancellationToken).ConfigureAwait(false);
                return done == length;
            }
            finally
            {
                await (open?.CloseAsync() ?? Task.CompletedTask).ConfigureAwait(false);
                await (read?.CloseAsync() ?? Task.CompletedTask).ConfigureAwait(false);
            }
        }

        // A server that can't flush at all has written it once it says so, as far as anyone can know
        private async Task FlushAsync(ISmbFile open, CancellationToken cancellationToken)
        {
            if (storage.CanFlush != false && !await open.FlushAsync(cancellationToken).ConfigureAwait(false))
            {
                throw new TransferException($"The server couldn't save '{file.PartialPath}' to its disk", TransferErrorKind.Network, isTransient: true, side: TransferSide.Target);
            }
        }

        public async Task<Stream> OpenReadAsync(ByteRange range, CancellationToken cancellationToken) =>
            (await new SmbSource(storage, file.PartialPath, file.PartialPath).OpenReadAsync(new ReadRequest(range), cancellationToken).ConfigureAwait(false)).Content;

        public async Task CompleteAsync(CancellationToken cancellationToken)
        {
            using var lease = await storage.LeaseAsync(cancellationToken).ConfigureAwait(false);
            var connection = lease.Connection;
            async Task<bool> ExistsAsync(string path) => await connection.GetAsync(storage.FullPath(path), cancellationToken).ConfigureAwait(false) != null;

            if (await ExistsAsync(file.PartialPath).ConfigureAwait(false))
            {
                var open = await connection.OpenAsync(storage.FullPath(file.PartialPath), SmbOpenMode.Write, cancellationToken).ConfigureAwait(false);
                try
                {
                    var length = request.Source.Length ?? _durable.End;
                    if (file.CheckLength(await open.GetLengthAsync(cancellationToken).ConfigureAwait(false), length))
                    {
                        await open.SetLengthAsync(length, cancellationToken).ConfigureAwait(false);
                        await FlushAsync(open, cancellationToken).ConfigureAwait(false);
                    }
                    if (ModifiedTime.Of(request.Source) is { } modified)
                    {
                        try
                        {
                            await open.SetModifiedAsync(modified, cancellationToken).ConfigureAwait(false);
                        }
                        catch (TransferException ex) when (!ex.IsTransient)
                        {
                            // A server that doesn't allow it still has the file
                        }
                    }
                }
                finally
                {
                    await open.CloseAsync().ConfigureAwait(false);
                }
            }
            await file.TakeNameAsync(async (path, replace) =>
            {
                try
                {
                    await connection.RenameAsync(storage.FullPath(file.PartialPath), storage.FullPath(path), replace, cancellationToken).ConfigureAwait(false);
                    return true;
                }
                catch (TransferException ex) when (ex.Kind == TransferErrorKind.AlreadyExists && !replace)
                {
                    return false;
                }
            }, ExistsAsync, cancellationToken).ConfigureAwait(false);
        }

        public async Task AbortAsync(CancellationToken cancellationToken)
        {
            using var lease = await storage.LeaseAsync(cancellationToken).ConfigureAwait(false);
            var full = storage.FullPath(file.PartialPath);
            if (await lease.Connection.GetAsync(full, cancellationToken).ConfigureAwait(false) is { } entry)
            {
                await lease.Connection.DeleteAsync(full, entry, cancellationToken).ConfigureAwait(false);
            }
        }

        // Each part opens and closes the file itself, so nothing is left open
        public ValueTask DisposeAsync() => default;
    }
}
