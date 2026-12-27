namespace Naqel.Plugin.BitTorrent;

/// <summary>
/// The blocks of torrents' files on servers that were written or read last, kept in memory, up to so many bytes for all
/// torrents: MonoTorrent reads a piece again to compare it where its blocks came out of order, and peers ask for one block
/// after another, neither of which is to go to the server each time.
/// </summary>
/// <param name="capacity">The most bytes kept</param>
internal sealed class BlockCache(long capacity)
{
    private readonly Lock _lock = new();
    private readonly Dictionary<Key, LinkedListNode<(Key Key, byte[] Content)>> _blocks = [];
    // The ones used last at the end
    private readonly LinkedList<(Key Key, byte[] Content)> _order = [];
    private long _size;

    private readonly record struct Key(object Owner, int Place, long Position);

    /// <summary>Copies what's at a position into <paramref name="buffer"/>, if a block with all of it begins there.</summary>
    public bool TryRead(object owner, int place, long position, Memory<byte> buffer)
    {
        lock (_lock)
        {
            if (!_blocks.TryGetValue(new Key(owner, place, position), out var block) || block.Value.Content.Length < buffer.Length)
            {
                return false;
            }
            _order.Remove(block);
            _order.AddLast(block);
            block.Value.Content.AsMemory(0, buffer.Length).CopyTo(buffer);
            return true;
        }
    }

    /// <summary>Keeps a copy of a block, in the place of one that begins there.</summary>
    public void Put(object owner, int place, long position, ReadOnlySpan<byte> content)
    {
        var key = new Key(owner, place, position);
        var kept = content.ToArray();
        lock (_lock)
        {
            Remove(key);
            _blocks[key] = _order.AddLast((key, kept));
            _size += kept.Length;
            while (_size > capacity && _order.First is { } oldest)
            {
                Remove(oldest.Value.Key);
            }
        }
    }

    /// <summary>Drops all blocks of <paramref name="owner"/>.</summary>
    public void Forget(object owner)
    {
        lock (_lock)
        {
            foreach (var key in _blocks.Keys.Where(key => ReferenceEquals(key.Owner, owner)).ToList())
            {
                Remove(key);
            }
        }
    }

    private void Remove(Key key)
    {
        if (_blocks.Remove(key, out var block))
        {
            _order.Remove(block);
            _size -= block.Value.Content.Length;
        }
    }
}
