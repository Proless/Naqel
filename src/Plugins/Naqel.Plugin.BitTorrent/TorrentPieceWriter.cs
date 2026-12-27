using System.Runtime.CompilerServices;
using MonoTorrent;
using MonoTorrent.Client;
using MonoTorrent.PieceWriter;
using ReusableTasks;

namespace Naqel.Plugin.BitTorrent;

/// <summary>Where a torrent's content goes and comes from while it runs, by a file's place in the torrent.</summary>
internal interface ITorrentContent
{
    /// <summary>Writes a block of a file; it completes once it's kept, or never will be, and doesn't fail.</summary>
    Task WriteAsync(int place, long offset, ReadOnlyMemory<byte> content);

    /// <summary>Reads a file until <paramref name="buffer"/> is full.</summary>
    /// <exception cref="Exception">It couldn't be read, or has less than that</exception>
    Task ReadAsync(int place, long offset, Memory<byte> buffer);
}

/// <summary>
/// What MonoTorrent reads and writes files with, one for all torrents: it hands each file's to the content of its torrent
/// (<see cref="ITorrentContent"/>). What a torrent without one writes, such as a magnet link's while it only learns what it
/// holds, goes nowhere.
/// </summary>
internal sealed class TorrentPieceWriter : IPieceWriter
{
    private readonly ConditionalWeakTable<ITorrentManagerFile, Place> _places = [];

    /// <inheritdoc />
    public int OpenFiles => 0;

    /// <inheritdoc />
    public int MaximumOpenFiles { get; private set; }

    /// <summary>Has the files of a torrent in <paramref name="content"/> from now on, or in none.</summary>
    public void Use(TorrentManager manager, ITorrentContent? content)
    {
        for (var place = 0; place < manager.Files.Count; place++)
        {
            if (content == null)
            {
                _places.Remove(manager.Files[place]);
            }
            else
            {
                _places.AddOrUpdate(manager.Files[place], new Place(content, place));
            }
        }
    }

    /// <inheritdoc />
    public async ReusableTask<int> ReadAsync(ITorrentManagerFile file, long offset, Memory<byte> buffer)
    {
        if (!_places.TryGetValue(file, out var place))
        {
            return 0;
        }
        await place.Content.ReadAsync(place.Index, offset, buffer).ConfigureAwait(false);
        return buffer.Length;
    }

    /// <inheritdoc />
    public async ReusableTask WriteAsync(ITorrentManagerFile file, long offset, ReadOnlyMemory<byte> buffer)
    {
        if (_places.TryGetValue(file, out var place))
        {
            await place.Content.WriteAsync(place.Index, offset, buffer).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    /// <remarks>Whoever starts the torrent knows what's there, and tells MonoTorrent.</remarks>
    public ReusableTask<bool> ExistsAsync(ITorrentManagerFile file) => ReusableTask.FromResult(_places.TryGetValue(file, out _));

    /// <inheritdoc />
    /// <remarks>What has them closes and flushes them.</remarks>
    public ReusableTask CloseAsync(ITorrentManagerFile file) => default;

    /// <inheritdoc cref="CloseAsync"/>
    public ReusableTask FlushAsync(ITorrentManagerFile file) => default;

    /// <inheritdoc />
    public ReusableTask MoveAsync(ITorrentManagerFile file, string fullPath, bool overwrite) => throw new NotSupportedException("Naqel moves the files itself");

    /// <inheritdoc />
    public ReusableTask SetMaximumOpenFilesAsync(int maximumOpenFiles)
    {
        MaximumOpenFiles = maximumOpenFiles;
        return default;
    }

    /// <inheritdoc />
    public void Dispose()
    {
    }

    private sealed record Place(ITorrentContent Content, int Index);
}
