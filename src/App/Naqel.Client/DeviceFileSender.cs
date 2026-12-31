using System.Collections.Concurrent;
using Naqel.Contracts;

namespace Naqel.Client;

/// <summary>
/// Sends files of this computer to a Naqel that can't read them itself, for as long as it runs: it announces them, and answers each part
/// a transfer there wants (<see cref="IDeviceFileOperations"/>), however often the connection breaks meanwhile.
/// </summary>
/// <example>
/// <code>
/// await using var sender = new DeviceFileSender(client.DeviceFiles);
/// foreach (var files in await sender.AddAsync(["/home/me/Trip"]))
/// {
///     await client.Transfers.AddAsync(new AddTransferRequest(files.Link) { Destination = destination, Folder = files.IsFolder ? files.Name : "" });
/// }
/// </code>
/// </example>
public sealed class DeviceFileSender : IAsyncDisposable
{
    private static readonly TimeSpan ShortestWait = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan LongestLeaving = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan LongestAnswer = TimeSpan.FromSeconds(45);
    private static readonly TimeSpan LongestWait = TimeSpan.FromSeconds(10);

    private readonly IDeviceFileOperations _operations;
    private readonly ConcurrentDictionary<string, Sent> _all = new(StringComparer.Ordinal);
    private readonly CancellationTokenSource _stopping = new();
    private readonly ConcurrentDictionary<DeviceRange, Task> _sending = new();
    private readonly Lock _lock = new();
    private readonly string _id = Guid.NewGuid().ToString("N");
    private CancellationTokenSource _changed = new();
    private Task? _running;

    /// <summary>
    /// Creates a sender.
    /// </summary>
    /// <param name="operations">The Naqel to send to (<see cref="NaqelClient.DeviceFiles"/>)</param>
    public DeviceFileSender(IDeviceFileOperations operations) => _operations = operations ?? throw new ArgumentNullException(nameof(operations));

    /// <summary>
    /// Announces files and folders of this computer, and sends them from now on as transfers want them.
    /// </summary>
    /// <param name="paths">Their paths</param>
    /// <param name="cancellationToken">Stops announcing them</param>
    /// <returns>Each of them, with the link to add a transfer for</returns>
    /// <exception cref="IOException">One can't be read</exception>
    /// <exception cref="NaqelException">Naqel doesn't take them</exception>
    public async Task<IReadOnlyList<DeviceFiles>> AddAsync(IEnumerable<string> paths, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ObjectDisposedException.ThrowIf(_stopping.IsCancellationRequested, this);
        var added = new List<DeviceFiles>();
        // One by one, as two can have the same name
        foreach (var path in paths)
        {
            var root = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)));
            var files = root == null ? [] : FilesAt(path, root);
            foreach (var announced in await _operations.AddAsync(new AddDeviceFilesRequest(files), cancellationToken).ConfigureAwait(false))
            {
                Send(announced, root!);
                added.Add(announced);
            }
        }
        return added;
    }

    /// <summary>
    /// Goes on sending what was announced before, such as before this program was closed, where the same files are still there.
    /// </summary>
    /// <param name="id">Which files (<see cref="DeviceFiles.Id"/>)</param>
    /// <param name="path">The file, or the folder</param>
    /// <param name="cancellationToken">Stops looking them up</param>
    /// <returns>Whether they're the same, by their names, sizes and dates</returns>
    /// <exception cref="NaqelException">Nothing needs them anymore (<see cref="NaqelErrorCode.NotFound"/>)</exception>
    public async Task<bool> ContinueAsync(string id, string path, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(path);
        ObjectDisposedException.ThrowIf(_stopping.IsCancellationRequested, this);
        var announced = await _operations.GetAsync(id, cancellationToken).ConfigureAwait(false);
        var root = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)));
        if (root == null || !announced.Files.All(file => IsSame(file, FileAt(root, file))))
        {
            return false;
        }
        Send(announced, root);
        return true;
    }

    /// <summary>
    /// Stops sending; the transfers that still need the files wait until they're sent again.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        if (_stopping.IsCancellationRequested)
        {
            return;
        }
        await _stopping.CancelAsync().ConfigureAwait(false);
        Task? running;
        lock (_lock)
        {
            running = _running;
        }
        if (running != null)
        {
            await running.ConfigureAwait(false);
            await LeaveAsync().ConfigureAwait(false);
        }
        _stopping.Dispose();
        _changed.Dispose();
    }

    // So the transfers don't wait a minute to see it
    private async Task LeaveAsync()
    {
        using var limited = new CancellationTokenSource(LongestLeaving);
        try
        {
            await _operations.NextAsync(new NextDeviceRangeRequest([.. _all.Keys]) { IsLeaving = true }, limited.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is OperationCanceledException or NaqelException or HttpRequestException or IOException or ObjectDisposedException)
        {
            // It sees it all the same, only later
        }
    }

    private static List<DeviceFile> FilesAt(string path, string root) =>
        [.. (Directory.Exists(path) ? new DirectoryInfo(path).EnumerateFiles("*", SearchOption.AllDirectories) : [new FileInfo(path)])
            .Select(file => new DeviceFile(Path.GetRelativePath(root, file.FullName).Replace(Path.DirectorySeparatorChar, '/'), file.Length) { Modified = file.LastWriteTimeUtc })];

    private static FileInfo FileAt(string root, DeviceFile file) => new(Path.Combine(root, file.Path.Replace('/', Path.DirectorySeparatorChar)));

    // To the millisecond, as whoever announced it may know no better
    private static bool IsSame(DeviceFile file, FileInfo now) => now.Exists && now.Length == file.Size
        && (file.Modified == null || file.Modified.Value.ToUnixTimeMilliseconds() == new DateTimeOffset(now.LastWriteTimeUtc).ToUnixTimeMilliseconds());

    private void Send(DeviceFiles files, string root)
    {
        _all[files.Id] = new Sent(files, root);
        lock (_lock)
        {
            _running ??= Task.Run(RunAsync, CancellationToken.None);
        }
        AskAnew();
    }

    private void AskAnew() => Interlocked.Exchange(ref _changed, new CancellationTokenSource()).Cancel();

    private async Task RunAsync()
    {
        var wait = ShortestWait;
        while (!_stopping.IsCancellationRequested)
        {
            try
            {
                using var either = CancellationTokenSource.CreateLinkedTokenSource(_stopping.Token, _changed.Token);
                if (_all.IsEmpty)
                {
                    await Task.Delay(Timeout.Infinite, either.Token).ConfigureAwait(false);
                }
                // It answers sooner, unless the connection is gone without a word
                either.CancelAfter(LongestAnswer);
                var next = await _operations.NextAsync(new NextDeviceRangeRequest([.. _all.Keys]) { Sending = [.. _sending.Keys], SenderId = _id }, either.Token).ConfigureAwait(false);
                wait = ShortestWait;
                foreach (var id in next.Forgotten)
                {
                    _all.TryRemove(id, out _);
                }
                if (next.Range is { } range && _all.TryGetValue(range.Id, out var files))
                {
                    var begin = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    // Beside those it's sent with, so none ends before it's known
                    _sending[range] = SendAsync(files, range, begin.Task);
                    begin.SetResult();
                }
            }
            catch (OperationCanceledException)
            {
                // Stopping, or there's something else to ask
            }
            catch (ObjectDisposedException)
            {
                // The client it sends with is gone
                break;
            }
            catch (Exception ex) when (ex is NaqelException or HttpRequestException or IOException)
            {
                // It may be restarting
                await Task.Delay(wait, _stopping.Token).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                wait = wait * 2 < LongestWait ? wait * 2 : LongestWait;
            }
        }
        await Task.WhenAll(_sending.Values).ConfigureAwait(false);
    }

    private async Task SendAsync(Sent sent, DeviceRange range, Task begin)
    {
        await begin.ConfigureAwait(false);
        try
        {
            var file = sent.Files.Files[range.File];
            var now = FileAt(sent.Root, file);
            FileStream? content = null;
            try
            {
                content = IsSame(file, now) ? new FileStream(now.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, bufferSize: 0, useAsync: true) : null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // It isn't there as it was either
            }
            if (content == null)
            {
                await _operations.RefuseAsync(range.Id, range.File, _stopping.Token).ConfigureAwait(false);
                return;
            }
            await using (content.ConfigureAwait(false))
            {
                content.Position = range.Offset;
                await _operations.SendAsync(range.Id, range.File, range.Offset, new Part(content, range.Length), _stopping.Token).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or NaqelException or HttpRequestException or IOException or ObjectDisposedException)
        {
            // It's asked for again where it's still wanted, but not at once, as that may fail the same way
            await Task.Delay(ShortestWait, _stopping.Token).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
        finally
        {
            _sending.TryRemove(range, out _);
            // It may have been refused another while it sent as many as it may
            AskAnew();
        }
    }

    private sealed record Sent(DeviceFiles Files, string Root);

    /// <summary>The next bytes of a file, as a stream of its own.</summary>
    private sealed class Part(FileStream file, long length) : Stream
    {
        private long _left = length;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            var read = await file.ReadAsync(buffer[..(int)Math.Min(buffer.Length, _left)], cancellationToken).ConfigureAwait(false);
            _left -= read;
            return read;
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override int Read(byte[] buffer, int offset, int count)
        {
            var read = file.Read(buffer, offset, (int)Math.Min(count, _left));
            _left -= read;
            return read;
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
