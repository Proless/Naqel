using Naqel.Storage;
using Naqel.Streams;
using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace Naqel.Files;

/// <summary>
/// What a <see cref="FileTarget"/> does when the file already exists.
/// </summary>
public enum FileConflict
{
    /// <summary>Replace the existing file.</summary>
    Overwrite,

    /// <summary>Fail with <see cref="TransferErrorKind.AlreadyExists"/> before transferring anything.</summary>
    Fail,

    /// <summary>Keep the existing file and write to a new name, such as <c>report (1).pdf</c>, also when one appears while the
    /// transfer runs.</summary>
    KeepBoth
}

/// <summary>
/// Writes a local file, for example a download.
/// </summary>
/// <remarks>
/// The content is written to a partial file of the transfer's own next to the file, such as
/// <c>name.3f9c2a71.naqel-part</c> (<see cref="StorageFileNames"/>), is flushed to the disk, and takes the file's name in
/// one step when the transfer completes. So the file never exists half-written, and transfers that write the same file at
/// once don't mix. Parts are written in parallel at their offsets. A partial file is kept when the transfer fails or is
/// canceled, and its path is the session's <see cref="ITargetSession.ResumeToken"/>.
/// </remarks>
public sealed class FileTarget : ICopyingTarget
{
    private const string DefaultName = "download";

    private readonly string? _file;
    private readonly string? _directory;
    private readonly Func<SourceInfo, string?>? _nameSelector;
    private readonly Func<string, string>? _storagePath;

    private FileTarget(string? file, string? directory, Func<SourceInfo, string?>? nameSelector, FileConflict conflict, Func<string, string>? storagePath = null)
    {
        _file = file;
        _directory = directory;
        _nameSelector = nameSelector;
        Conflict = conflict;
        _storagePath = storagePath;
    }

    // The same target, whose sessions say the path in a storage of the file they wrote, from its full path
    internal FileTarget ReportingStoragePath(Func<string, string> storagePath) => new(_file, _directory, _nameSelector, Conflict, storagePath);

    /// <summary>
    /// Writes the file at <paramref name="path"/>.
    /// </summary>
    /// <param name="path">The file to write</param>
    /// <param name="conflict">What to do when the file already exists</param>
    public static FileTarget At(string path, FileConflict conflict = FileConflict.Overwrite)
    {
        return new FileTarget(System.IO.Path.GetFullPath(path ?? throw new ArgumentNullException(nameof(path))), null, null, conflict);
    }

    /// <summary>
    /// Writes a file in <paramref name="directory"/>, named by <paramref name="nameSelector"/> or else by
    /// <see cref="SourceInfo.Name"/>. The name is made safe first, so it always stays inside the directory, and the same rules apply on every OS: characters Windows doesn't allow become <c>_</c>, names it
    /// reserves such as <c>CON</c> get a <c>_</c> in front, and long names are shortened, keeping their extension.
    /// </summary>
    /// <param name="directory">The directory to write the file in; it's created when missing</param>
    /// <param name="nameSelector">Picks the file name; <c>null</c> or a <c>null</c> result uses the source's name</param>
    /// <param name="conflict">What to do when the file already exists</param>
    public static FileTarget InDirectory(string directory, Func<SourceInfo, string?>? nameSelector = null, FileConflict conflict = FileConflict.Overwrite)
    {
        return new FileTarget(null, System.IO.Path.GetFullPath(directory ?? throw new ArgumentNullException(nameof(directory))), nameSelector, conflict);
    }

    /// <summary>
    /// What to do when the file already exists.
    /// </summary>
    public FileConflict Conflict { get; }

    /// <inheritdoc />
    public TargetCapabilities Capabilities { get; } = new()
    {
        ParallelParts = true,
        SplittableParts = true,
        ResumableParts = true,
        Resumable = true,
        Verifiable = true
    };

    /// <inheritdoc />
    /// <remarks>
    /// Another file of this computer, which the system copies where it can: at once on a file system whose files can share
    /// their content, such as Btrfs, and on its server for a share.
    /// </remarks>
    public bool CanCopy(ITransferSource source) => source is FileSource && SystemCopy.IsSupported;

    /// <inheritdoc />
    public Task<ITargetSession> OpenAsync(TargetOpenRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        try
        {
            var path = PathOf(request.Source);
            if (request.ResumeToken is string token)
            {
                // Continue writing the partial file of an earlier transfer, but only one this target could have written:
                // a checkpoint mustn't make it write somewhere else
                if (!IsOwnPartialFile(token))
                {
                    throw new TransferException($"The partial file '{token}' doesn't belong to this target", TransferErrorKind.NotFound, side: TransferSide.Target);
                }
                if (!File.Exists(token))
                {
                    throw new TransferException($"There is no partial file '{token}' to continue", TransferErrorKind.NotFound, side: TransferSide.Target);
                }
                return Task.FromResult<ITargetSession>(new FileSession(path, token, request.Source.Length, Conflict, request.BufferSize, _storagePath));
            }

            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
            if (Conflict == FileConflict.Fail && AtomicFile.IsTaken(path))
            {
                throw AlreadyExists(path);
            }
            using var file = CreatePartial(path);
            if (request.Source.Length is long length)
            {
                // Reserve the space up front: parallel parts write at their offsets, and a full disk fails early
                file.SetLength(length);
            }
            return Task.FromResult<ITargetSession>(new FileSession(path, file.Name, request.Source.Length, Conflict, request.BufferSize, _storagePath));
        }
        catch (Exception ex) when (FileErrors.Map(ex, TransferSide.Target) is { } error)
        {
            throw error;
        }
    }

    /// <summary>
    /// Whether <paramref name="token"/> is a full path to a partial file this target could have written: the file's
    /// own, or, when the target picks the name, one in its directory.
    /// </summary>
    private bool IsOwnPartialFile(string token)
    {
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!StorageFileNames.IsPartial(token) || !System.IO.Path.IsPathFullyQualified(token) ||
            !string.Equals(System.IO.Path.GetFullPath(token), token, comparison))
        {
            return false;
        }
        var directory = _directory ?? System.IO.Path.GetDirectoryName(_file)!;
        return string.Equals(System.IO.Path.GetDirectoryName(token), System.IO.Path.TrimEndingDirectorySeparator(directory), comparison) &&
            // A file kept next to an existing one, or a name from the source, can be any file in the directory
            (_file == null || Conflict == FileConflict.KeepBoth ||
                StorageFileNames.IsPartialOf(System.IO.Path.GetFileName(token), System.IO.Path.GetFileName(_file), OperatingSystem.IsWindows()));
    }

    // One that's there belongs to another transfer, so it's never opened
    private static FileStream CreatePartial(string path)
    {
        while (true)
        {
            var partial = Beside(path, StorageFileNames.CreatePartial(System.IO.Path.GetFileName(path)));
            try
            {
                return new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
            }
            catch (IOException) when (File.Exists(partial))
            {
            }
        }
    }

    private static string Beside(string path, string name) => System.IO.Path.Combine(System.IO.Path.GetDirectoryName(path)!, name);

    /// <summary>
    /// The full path of the file a session for <paramref name="source"/> writes, before
    /// <see cref="FileConflict.KeepBoth"/> gives it another name.
    /// </summary>
    public string PathOf(SourceInfo source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (_file != null)
        {
            return _file;
        }

        var name = FileNames.ToSafeName(_nameSelector?.Invoke(source) ?? source.Name) ?? DefaultName;
        return System.IO.Path.Combine(_directory!, name);
    }

    private static TransferException AlreadyExists(string path)
    {
        return new TransferException($"The file '{path}' already exists", TransferErrorKind.AlreadyExists, side: TransferSide.Target);
    }

    private sealed class FileSession : ITargetSession, IDurableSession, IVerifiableSession, ICopyingSession
    {
        private readonly string _partial;
        private readonly long? _length;
        private readonly FileConflict _conflict;
        private readonly int _bufferSize;
        private readonly Func<string, string>? _storagePath;
        private readonly DurableWrites _durable = new();
        private readonly string _wanted;
        private string _path;

        public FileSession(string path, string partial, long? length, FileConflict conflict, int bufferSize, Func<string, string>? storagePath)
        {
            _path = _wanted = path;
            _partial = partial;
            _length = length;
            _conflict = conflict;
            _bufferSize = bufferSize;
            _storagePath = storagePath;
        }

        public string? ResumeToken => _partial;

        public string? Location => _path;

        public IReadOnlyDictionary<string, string> Metadata => _storagePath == null
            ? new Dictionary<string, string>()
            : new Dictionary<string, string> { [StorageMetadata.Path] = _storagePath(_path), [StorageMetadata.PartialPath] = _storagePath(_partial) };

        public long DurableFrom(long position) => _durable.LengthFrom(position);

        public async Task WritePartAsync(ByteRange range, Stream content, CancellationToken cancellationToken)
        {
            var buffer = ArrayPool<byte>.Shared.Rent(_bufferSize);
            try
            {
                // Positional writes with no buffer of their own: every byte read from the content is in the file before
                // the next read, which lets a failed part continue where it stopped, and parallel parts share no position
#if NET8_0_OR_GREATER
                using var file = File.OpenHandle(_partial, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete, FileOptions.Asynchronous);
                await _durable.WriteAsync(range.Start, async written =>
                {
                    var position = range.Start;
                    int read;
                    while ((read = await content.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                    {
                        await RandomAccess.WriteAsync(file, buffer.AsMemory(0, read), position, cancellationToken).ConfigureAwait(false);
                        position += read;
                        await written(read).ConfigureAwait(false);
                    }
                }, token => Task.Run(() => RandomAccess.FlushToDisk(file), token).WaitAsync(token), cancellationToken).ConfigureAwait(false);
#else
                // Without RandomAccess, each part has its own unbuffered stream (a buffer size of 1 turns buffering
                // off), so its position is its own and every write goes straight to the file
                using var file = new FileStream(_partial, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete, bufferSize: 1, useAsync: true);
                file.Seek(range.Start, SeekOrigin.Begin);
                await _durable.WriteAsync(range.Start, async written =>
                {
                    int read;
                    while ((read = await content.ReadAsync(buffer, 0, buffer.Length, cancellationToken).ConfigureAwait(false)) > 0)
                    {
                        await file.WriteAsync(buffer, 0, read, cancellationToken).ConfigureAwait(false);
                        await written(read).ConfigureAwait(false);
                    }
                }, token => Task.Run(() => { file.Flush(flushToDisk: true); return true; }, token).WaitAsync(token), cancellationToken).ConfigureAwait(false);
#endif
            }
            catch (Exception ex) when (FileErrors.Map(ex, TransferSide.Target) is { } error)
            {
                throw error;
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }
        }

        public async Task<bool> CopyAsync(ITransferSource source, ByteRange range, IProgress<long> copied, CancellationToken cancellationToken)
        {
            try
            {
                return source is FileSource file && await SystemCopy.CopyAsync(file.Path, _partial, range, _durable, copied, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (FileErrors.Map(ex, TransferSide.Target) is { } error)
            {
                throw error;
            }
        }

        public async Task CompleteAsync(CancellationToken cancellationToken)
        {
            try
            {
                CheckLength(_length ?? _durable.End);
                for (var number = 1; await AtomicFile.TakeNameAsync(_partial, _path, replace: _conflict == FileConflict.Overwrite, cancellationToken).ConfigureAwait(false) != AtomicFile.Outcome.Moved; number++)
                {
                    // Someone created the file while the transfer ran, or it was there and is to be kept
                    if (_conflict == FileConflict.Fail)
                    {
                        throw AlreadyExists(_path);
                    }
                    _path = Beside(_wanted, StorageFileNames.WithNumber(System.IO.Path.GetFileName(_wanted), number));
                }
            }
            catch (Exception ex) when (FileErrors.Map(ex, TransferSide.Target) is { } error)
            {
                throw error;
            }
        }

        // One that's shorter lost something it was written, which giving it its length would only hide
        private void CheckLength(long length)
        {
            using var file = new FileStream(_partial, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
            if (file.Length < length)
            {
                throw new TransferException($"The file '{_partial}' has {file.Length} bytes of the {length} written", TransferErrorKind.Integrity, side: TransferSide.Target);
            }
            if (file.Length > length)
            {
                file.SetLength(length);
                file.Flush(flushToDisk: true);
            }
        }

        public Task AbortAsync(CancellationToken cancellationToken)
        {
            try
            {
                if (File.Exists(_partial))
                {
                    File.Delete(_partial);
                }
                return Task.CompletedTask;
            }
            catch (Exception ex) when (FileErrors.Map(ex, TransferSide.Target) is { } error)
            {
                throw error;
            }
        }

        public Task<Stream> OpenReadAsync(ByteRange range, CancellationToken cancellationToken)
        {
            try
            {
                var file = new FileStream(_partial, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, _bufferSize, useAsync: true);
                SystemCache.Forget(file, range);
                file.Seek(range.Start, SeekOrigin.Begin);
                return Task.FromResult<Stream>(file);
            }
            catch (Exception ex) when (FileErrors.Map(ex, TransferSide.Target) is { } error)
            {
                throw error;
            }
        }

        public ValueTask DisposeAsync()
        {
            // Each part opens and closes the file itself, so there is nothing left open
            return default;
        }
    }
}
