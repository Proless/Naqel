using System.Collections.Concurrent;
using Naqel.Plugins;
using Naqel.Storage;

namespace Naqel.Plugin.BitTorrent.Tests;

/// <summary>
/// A transfer's files kept in memory, whose storage a test can hold, make fail and look into.
/// </summary>
internal sealed class MemoryTransferFiles : ITransferFiles
{
    private readonly ConcurrentDictionary<string, byte[]> _contents = new();
    private readonly Lock _lock = new();
    private int _made;
    private int _open;

    /// <summary>Hears of each thing asked of the storage, with the file's path and where in it, before it's done, and may hold it or throw.</summary>
    public Func<string, string, long, CancellationToken, Task> Asked { get; set; } = (_, _, _, _) => Task.CompletedTask;

    /// <summary>What was asked of the storage, with the file's path in the transfer, where in it and how much.</summary>
    public ConcurrentQueue<(string What, string Path, long Position, int Length)> Log { get; } = new();

    public int Open => Volatile.Read(ref _open);

    public int MostOpen { get; private set; }

    public List<SavedFile> Saved { get; } = [];

    public List<SavedFile> Unfinished { get; } = [];

    public bool ReadsBack => true;

    public bool RandomAccess => true;

    public string WorkFolder => throw new NotSupportedException();

    public Task<IDisposable> ReserveAsync(long length, CancellationToken cancellationToken) => throw new NotSupportedException();

    public bool PrefersWorkFolder => false;

    public string? FileName => null;

    /// <summary>What a file has.</summary>
    public byte[] ContentOf(SavedFile file) => _contents[file.StoragePath!];

    /// <summary>Puts a file into the storage.</summary>
    public SavedFile Put(string path, byte[] content)
    {
        var file = new SavedFile(path, path, path, content.Length);
        _contents[path] = content;
        return file;
    }

    public async Task<SavedFile> CreateAsync(string path, string? tag, CancellationToken cancellationToken)
    {
        await AskAsync("create", path, 0, 0, cancellationToken);
        var file = new SavedFile(path, $"{path}.{Interlocked.Increment(ref _made)}.part", null, null) { Tag = tag };
        _contents[file.StoragePath!] = [];
        lock (_lock)
        {
            Unfinished.Add(file);
        }
        return file;
    }

    public async Task<IStorageFile> OpenAsync(SavedFile file, bool write, CancellationToken cancellationToken)
    {
        await AskAsync("open", file.Path, 0, 0, cancellationToken);
        lock (_lock)
        {
            MostOpen = Math.Max(MostOpen, ++_open);
        }
        return new MemoryFile(this, file, write);
    }

    public Task<IStorageFile> OpenReadBackAsync(SavedFile file, CancellationToken cancellationToken) => OpenAsync(file, write: false, cancellationToken);

    public async Task<SavedFile> CompleteAsync(SavedFile file, long length, CancellationToken cancellationToken)
    {
        await AskAsync("complete", file.Path, length, 0, cancellationToken);
        Assert.Equal(length, _contents[file.StoragePath!].Length);
        _contents.TryRemove(file.StoragePath!, out var content);
        _contents[file.Path] = content!;
        var saved = file with { StoragePath = file.Path, Location = file.Path, Length = length };
        lock (_lock)
        {
            Unfinished.Remove(file);
            Saved.Add(saved);
        }
        return saved;
    }

    public Task AddAsync(SavedFile file, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            Saved.Add(file);
        }
        return Task.CompletedTask;
    }

    public async Task DeleteAsync(SavedFile file, CancellationToken cancellationToken)
    {
        await AskAsync("delete", file.Path, 0, 0, cancellationToken);
        _contents.TryRemove(file.StoragePath!, out _);
        lock (_lock)
        {
            Unfinished.Remove(file);
        }
    }

    public Task<IReadOnlyList<SavedFile>> GetSavedAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<SavedFile>>([.. Saved]);

    public Task<IReadOnlyList<SavedFile>> GetUnfinishedAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<SavedFile>>([.. Unfinished]);

    public Task<SavedFile> SaveAsync(string file, string path, string? tag, IProgress<TransferProgress>? progress, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<SavedFile> SaveAsync(ITransferSource content, string path, string? tag, IProgress<TransferProgress>? progress, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<IReadOnlyList<SavedFile>> FindAsync(IReadOnlyCollection<string> paths, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<IReadOnlyList<SavedFile>> ForgetMissingAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

    private Task AskAsync(string what, string path, long position, int length, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Log.Enqueue((what, path, position, length));
        return Asked(what, path, position, cancellationToken);
    }

    private sealed class MemoryFile(MemoryTransferFiles files, SavedFile file, bool write) : IStorageFile
    {
        public async Task<int> ReadAsync(long position, Memory<byte> buffer, CancellationToken cancellationToken)
        {
            await files.AskAsync("read", file.Path, position, buffer.Length, cancellationToken);
            lock (files._lock)
            {
                var content = files._contents[file.StoragePath!];
                var count = (int)Math.Clamp(content.Length - position, 0, buffer.Length);
                content.AsMemory((int)Math.Min(position, content.Length), count).CopyTo(buffer);
                return count;
            }
        }

        public async Task WriteAsync(long position, ReadOnlyMemory<byte> content, CancellationToken cancellationToken)
        {
            Assert.True(write, "It was opened to be read");
            await files.AskAsync("write", file.Path, position, content.Length, cancellationToken);
            lock (files._lock)
            {
                var before = files._contents[file.StoragePath!];
                var after = new byte[Math.Max(before.Length, position + content.Length)];
                before.CopyTo(after, 0);
                content.CopyTo(after.AsMemory((int)position));
                files._contents[file.StoragePath!] = after;
            }
        }

        public Task FlushAsync(CancellationToken cancellationToken) => files.AskAsync("flush", file.Path, 0, 0, cancellationToken);

        public ValueTask DisposeAsync()
        {
            files.Log.Enqueue(("close", file.Path, 0, 0));
            Interlocked.Decrement(ref files._open);
            return default;
        }
    }
}
