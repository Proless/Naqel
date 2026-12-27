using System.Runtime.CompilerServices;
using MonoTorrent;
using MonoTorrent.Client;
using MonoTorrent.PieceWriter;
using ReusableTasks;

namespace Naqel.Plugin.BitTorrent;

/// <summary>
/// What MonoTorrent reads and writes files with, one for all torrents: it hands each file's to the store of its torrent
/// (<see cref="TorrentStore"/>). What a torrent without one writes, such as a magnet link's while it only learns what it
/// holds, goes nowhere.
/// </summary>
internal sealed class TorrentPieceWriter : IPieceWriter
{
    private readonly ConditionalWeakTable<ITorrentManagerFile, Place> _places = [];

    /// <inheritdoc />
    public int OpenFiles => 0;

    /// <inheritdoc />
    public int MaximumOpenFiles { get; private set; }

    /// <summary>Has the files of a torrent in <paramref name="store"/> from now on, or in none.</summary>
    public void Use(TorrentManager manager, TorrentStore? store)
    {
        for (var place = 0; place < manager.Files.Count; place++)
        {
            if (store == null)
            {
                _places.Remove(manager.Files[place]);
            }
            else
            {
                _places.AddOrUpdate(manager.Files[place], new Place(store, place));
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
        await place.Store.ReadAsync(place.Index, offset, buffer).ConfigureAwait(false);
        return buffer.Length;
    }

    /// <inheritdoc />
    public async ReusableTask WriteAsync(ITorrentManagerFile file, long offset, ReadOnlyMemory<byte> buffer)
    {
        if (_places.TryGetValue(file, out var place))
        {
            await place.Store.WriteAsync(place.Index, offset, buffer).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    /// <remarks>Whoever starts the torrent knows what's there, and tells MonoTorrent.</remarks>
    public ReusableTask<bool> ExistsAsync(ITorrentManagerFile file) => ReusableTask.FromResult(_places.TryGetValue(file, out _));

    /// <inheritdoc />
    /// <remarks>The store closes and flushes them.</remarks>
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

    private sealed record Place(TorrentStore Store, int Index);
}
