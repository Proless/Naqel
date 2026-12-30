using System.Buffers;
using System.Security.Cryptography;
using MonoTorrent;

namespace Naqel.Plugin.BitTorrent;

/// <summary>Reads what a file has, by its place in the torrent, from an offset on until <paramref name="buffer"/> is full.</summary>
/// <returns>Whether it has as much</returns>
internal delegate Task<bool> ReadContent(int place, long offset, Memory<byte> buffer, CancellationToken cancellationToken);

/// <summary>
/// Compares pieces with the torrent's hashes, as MonoTorrent does while it downloads them, for what it can't: pieces as
/// a storage has them, whenever Naqel needs to know.
/// </summary>
internal sealed class PieceChecker
{
    private const int ReadAtOnce = 1024 * 1024;
    // The leaves of version 2's hash tree
    private const int LeafLength = 16 * 1024;
    private const int LeafHashLength = 32;

    private readonly Torrent _torrent;
    private readonly TorrentLayout _layout;
    private readonly IPieceHashes _hashes;

    public PieceChecker(Torrent torrent, TorrentLayout layout)
    {
        _torrent = torrent;
        _layout = layout;
        _hashes = torrent.CreatePieceHashes();
    }

    /// <summary>
    /// Whether a piece is as the torrent says, or <c>null</c> where the torrent doesn't have its hash, as one of version 2
    /// alone that came from a magnet link.
    /// </summary>
    public async Task<bool?> IsRightAsync(int piece, ReadContent read, CancellationToken cancellationToken)
    {
        if (_hashes.HasV1Hashes)
        {
            using var sha1 = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
            return await HashAsync(piece, sha1.AppendData, read, cancellationToken).ConfigureAwait(false) && sha1.GetHashAndReset().AsSpan().SequenceEqual(_hashes.GetHash(piece).V1Hash.Span);
        }
        if (HashOf(piece) is not { } expected)
        {
            return null;
        }
        var leaves = new List<byte[]>();
        return await HashAsync(piece, content =>
        {
            for (var start = 0; start < content.Length; start += LeafLength)
            {
                leaves.Add(SHA256.HashData(content.Slice(start, Math.Min(LeafLength, content.Length - start))));
            }
        }, read, cancellationToken).ConfigureAwait(false) && RootOf(leaves, LeavesIn(piece)).AsSpan().SequenceEqual(expected.Span);
    }

    private delegate void Append(ReadOnlySpan<byte> content);

    private async Task<bool> HashAsync(int piece, Append append, ReadContent read, CancellationToken cancellationToken)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(ReadAtOnce);
        try
        {
            foreach (var (place, start, length) in _layout.SegmentsOf(piece))
            {
                for (var done = 0; done < length;)
                {
                    var content = buffer.AsMemory(0, Math.Min(ReadAtOnce, length - done));
                    if (place == null)
                    {
                        content.Span.Clear();
                    }
                    else if (!await read(place.Value, start + done, content, cancellationToken).ConfigureAwait(false))
                    {
                        return false;
                    }
                    append(content.Span);
                    done += content.Length;
                }
            }
            return true;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    // Version 2's hash of a piece, which is the root of the tree over its leaves
    private ReadOnlyMemory<byte>? HashOf(int piece)
    {
        try
        {
            return _hashes.GetHash(piece).V2Hash;
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    // A file's only piece has as many leaves as it needs, to a power of two, and any other as many as fit in one
    private int LeavesIn(int piece)
    {
        var (place, _, length) = _layout.SegmentsOf(piece).First();
        return _torrent.Files[place!.Value].PieceCount > 1 ? _layout.PieceLength / LeafLength : (int)System.Numerics.BitOperations.RoundUpToPowerOf2((uint)((length + LeafLength - 1) / LeafLength));
    }

    private static byte[] RootOf(List<byte[]> hashes, int leaves)
    {
        while (hashes.Count < leaves)
        {
            hashes.Add(new byte[LeafHashLength]);
        }
        while (hashes.Count > 1)
        {
            hashes = [.. Enumerable.Range(0, hashes.Count / 2).Select(i => SHA256.HashData([.. hashes[2 * i], .. hashes[2 * i + 1]]))];
        }
        return hashes[0];
    }
}
