using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using Naqel.Contracts;
using Naqel.Plugins;
using Naqel.Storage;

namespace Naqel.Application;

/// <summary>
/// A file, or a folder with its files, of the user's device, as a storage jobs can read from while the device is there.
/// </summary>
internal sealed class DeviceStorage : IStorage
{
    private readonly DeviceRanges _ranges;
    private readonly Dictionary<string, int> _files = new(StringComparer.Ordinal);
    private readonly HashSet<string> _folders = new(StringComparer.Ordinal);
    private volatile Device? _device;

    public DeviceStorage(DeviceFiles about, DateTimeOffset addedAt, DeviceRanges ranges)
    {
        (About, AddedAt, _ranges) = (about, addedAt, ranges);
        for (var i = 0; i < about.Files.Count; i++)
        {
            var path = about.Files[i].Path;
            _files.Add(path, i);
            for (var slash = path.LastIndexOf('/'); slash > 0 && _folders.Add(path[..slash]); slash = path.LastIndexOf('/', slash - 1))
            {
            }
        }
    }

    public string Id => About.Id;

    public DeviceFiles About { get; }

    public DateTimeOffset AddedAt { get; }

    /// <summary>Who can send the files, or <c>null</c> where nobody has said so since Naqel started.</summary>
    public Device? Device
    {
        get => _device;
        set => _device = value;
    }

    /// <summary>Whether the files can be sent now.</summary>
    public bool IsPresent => _device is { IsPresent: true };

    /// <inheritdoc />
    public StorageCapabilities Capabilities { get; } = new();

    /// <summary>Notes that the device sent something.</summary>
    public void Seen() => _device?.Seen();

    /// <inheritdoc />
    public Task<StorageItem?> GetAsync(string path, CancellationToken cancellationToken) =>
        Task.FromResult(_files.TryGetValue(path, out var file) ? ItemOf(file) : path.Length == 0 || _folders.Contains(path) ? FolderAt(path) : null);

    /// <inheritdoc />
#pragma warning disable CS1998 // It's all known already
    public async IAsyncEnumerable<StorageItem> ListAsync(string folder, bool recursive, [EnumeratorCancellation] CancellationToken cancellationToken)
#pragma warning restore CS1998
    {
        if (folder.Length > 0 && !_folders.Contains(folder))
        {
            throw new TransferException($"There's no folder {folder}", TransferErrorKind.NotFound, side: TransferSide.Source);
        }
        foreach (var child in _folders.Where(IsWithin))
        {
            yield return FolderAt(child);
        }
        for (var i = 0; i < About.Files.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (IsWithin(About.Files[i].Path))
            {
                yield return ItemOf(i);
            }
        }

        bool IsWithin(string path)
        {
            var start = folder.Length == 0 ? 0 : folder.Length + 1;
            return (folder.Length == 0 || path.Length > start && path[folder.Length] == '/' && path.StartsWith(folder, StringComparison.Ordinal))
                && (recursive || path.IndexOf('/', start) < 0);
        }
    }

    /// <inheritdoc />
    public ITransferSource OpenRead(StorageItem file) =>
        _files.TryGetValue(file.Path, out var index) ? new Source(this, index) : throw new TransferException($"There's no file {file.Path}", TransferErrorKind.NotFound, side: TransferSide.Source);

    /// <inheritdoc />
    public ITransferTarget OpenWrite(string path, WriteMode mode, SourceInfo? info) =>
        throw new TransferException("Nothing can be saved to the user's device", TransferErrorKind.Unsupported, side: TransferSide.Target);

    private static StorageItem FolderAt(string path) => new(path, NameOf(path), IsFolder: true);

    private StorageItem ItemOf(int index)
    {
        var file = About.Files[index];
        return new StorageItem(file.Path, NameOf(file.Path), IsFolder: false) { Size = file.Size, Modified = file.Modified, Version = VersionOf(file) };
    }

    private static string NameOf(string path) => path[(path.LastIndexOf('/') + 1)..];

    private static string VersionOf(DeviceFile file) => FormattableString.Invariant($"{file.Size}:{file.Modified?.ToUnixTimeMilliseconds()}");

    private sealed class Source(DeviceStorage files, int index) : ITransferSource
    {
        // So that a few parts at once don't take every connection a browser has
        private const int MostConnections = 3;

        private readonly DeviceFile _file = files.About.Files[index];

        public Task<SourceInfo> GetInfoAsync(CancellationToken cancellationToken) => Task.FromResult(Describe());

        public Task<SourceRead> OpenReadAsync(ReadRequest request, CancellationToken cancellationToken)
        {
            var info = Describe();
            if (request.IfVersion != null && request.IfVersion != info.Version)
            {
                throw new TransferException("The file changed", TransferErrorKind.SourceChanged, side: TransferSide.Source);
            }
            if (!files.IsPresent)
            {
                throw new JobErrorException(DeviceErrors.Absent(), TransferSide.Source);
            }
            var end = request.Range.Length is { } length ? Math.Min(_file.Size, request.Range.Start + length) : _file.Size;
            return Task.FromResult(new SourceRead(new RangesStream(files, index, request.Range.Start, end), info));
        }

        private SourceInfo Describe() => new()
        {
            Length = _file.Size,
            SupportsRanges = true,
            // The device may be slow, or gone for a moment, which the stream watches itself
            MayPause = true,
            MaxConnections = MostConnections,
            Identity = $"device:{files.Id}/{_file.Path}",
            Version = VersionOf(_file),
            Name = NameOf(_file.Path),
            LastModified = _file.Modified
        };
    }

    /// <summary>
    /// Part of a file, asked for range by range as it's read.
    /// </summary>
    private sealed class RangesStream(DeviceStorage files, int file, long start, long end) : Stream
    {
        // How often nothing may come of a range in a row, such as from a page that can't read the file but doesn't say so
        private const int MostEmpty = 10;

        private long _position = start;
        private WantedRange? _range;
        private int _empty;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        [SuppressMessage("Design", "CA1065:Do not raise exceptions in unexpected locations", Justification = "As streams that can't seek do")]
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            while (_position < end && buffer.Length > 0)
            {
                _range ??= files._ranges.Want(files, file, _position, end - _position);
                var read = await _range.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
                _position += read;
                if (read == 0 || _range.Received == _range.Length)
                {
                    _empty = _range.Received == 0 ? _empty + 1 : 0;
                    _range.Dispose();
                    _range = null;
                }
                if (read > 0)
                {
                    return read;
                }
                if (_empty == MostEmpty)
                {
                    throw new TransferException("The device didn't send the file", TransferErrorKind.Network, isTransient: true, side: TransferSide.Source);
                }
            }
            return 0;
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override int Read(byte[] buffer, int offset, int count) =>
            ReadAsync(buffer.AsMemory(offset, count), CancellationToken.None).AsTask().GetAwaiter().GetResult();

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _range?.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}

/// <summary>
/// Whoever can send files of the user's device, such as a web page, for as long as they ask what's wanted or send it.
/// </summary>
/// <param name="longestAbsence">How long after that they still count as there</param>
/// <param name="time">The clock</param>
internal sealed class Device(TimeSpan longestAbsence, TimeProvider time)
{
    private long _seen = time.GetTimestamp();
    private int _asking;

    public bool IsPresent => Volatile.Read(ref _asking) > 0 || time.GetElapsedTime(Volatile.Read(ref _seen)) < longestAbsence;

    public void Seen() => Volatile.Write(ref _seen, time.GetTimestamp());

    public void BeginAsking() => Interlocked.Increment(ref _asking);

    public void EndAsking()
    {
        Seen();
        Interlocked.Decrement(ref _asking);
    }
}

/// <summary>
/// What jobs that read from the user's device say. The UIs word it themselves, by its key.
/// </summary>
internal static class DeviceErrors
{
    /// <summary>The key of the message of a job that waits for the device.</summary>
    public const string AbsentKey = "naqel.deviceFiles.absent";

    /// <summary>Its English.</summary>
    public const string AbsentText = "Waiting for your device";

    /// <summary>The key of the message of a job whose file isn't on the device as it was.</summary>
    public const string ChangedKey = "naqel.deviceFiles.changed";

    /// <summary>Its English, with the file's <c>name</c>.</summary>
    public const string ChangedText = "{name} was changed, moved or deleted on your device";

    public static JobError Absent() => new(TransferErrorKind.Network, AbsentText, IsTransient: true) { Key = AbsentKey };

    public static JobError Changed(string name) => new(TransferErrorKind.NotFound, ChangedText.Replace("{name}", name, StringComparison.Ordinal), IsTransient: false)
    {
        Key = ChangedKey,
        Arguments = new Dictionary<string, string> { ["name"] = name }
    };
}
