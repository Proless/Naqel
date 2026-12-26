using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;

namespace Naqel.Engine;

/// <summary>
/// The hashes of the content as it passes, block by block, to compare what the target has with
/// (<see cref="TransferOptions.ReadBack"/>). A block ends at a multiple of its size, or sooner where a connection stopped, and
/// overlaps the next where one went on from before that. The parts of a run add theirs at the same time.
/// </summary>
internal sealed class BlockHashes
{
    // Each checkpoint has them all, so large content has larger blocks
    private const int MostBlocks = 4096;

    private readonly object _lock = new();
    // By where they start
    private readonly List<CheckpointHash> _blocks;
    private readonly long _blockSize;

    /// <param name="length">The length of the content, if it's known</param>
    /// <param name="blockSize">The size of a block, unless that makes too many</param>
    /// <param name="kept">Those of an earlier run that this one goes on from</param>
    public BlockHashes(long? length, long blockSize, IEnumerable<CheckpointHash>? kept = null)
    {
        _blockSize = Math.Max(1, ((length ?? 0) - 1) / MostBlocks / blockSize + 1) * blockSize;
        _blocks = (kept ?? []).OrderBy(block => block.Range.Start).ToList();
    }

    /// <summary>
    /// All of them, by where they start.
    /// </summary>
    public IReadOnlyList<CheckpointHash> All
    {
        get
        {
            lock (_lock)
            {
                return _blocks.ToArray();
            }
        }
    }

    /// <summary>
    /// How many bytes from <paramref name="position"/> on have a hash, without a gap.
    /// </summary>
    public long CoveredFrom(long position)
    {
        lock (_lock)
        {
            var end = position;
            foreach (var block in _blocks)
            {
                if (block.Range.Start > end)
                {
                    break;
                }
                end = Math.Max(end, block.Range.Start + block.Range.Length!.Value);
            }
            return end - position;
        }
    }

    /// <summary>
    /// Hashes what passes from <paramref name="position"/> on; disposing it keeps what passed so far.
    /// </summary>
    public Run StartAt(long position) => new(this, position);

    /// <summary>
    /// Forgets the blocks that start in a range, whose content may be another now.
    /// </summary>
    public void Forget(ByteRange range)
    {
        lock (_lock)
        {
            _blocks.RemoveAll(block => block.Range.Start >= range.Start && block.Range.Start - range.Start < range.Length);
        }
    }

    /// <summary>
    /// Forgets some, as what they're of is transferred again.
    /// </summary>
    public void Remove(IEnumerable<CheckpointHash> blocks)
    {
        var removed = new HashSet<CheckpointHash>(blocks);
        lock (_lock)
        {
            _blocks.RemoveAll(removed.Contains);
        }
    }

    private void Add(CheckpointHash block)
    {
        lock (_lock)
        {
            // Those the new one has too, such as the end of an attempt that failed, aren't needed anymore
            _blocks.RemoveAll(other => other.Range.Start >= block.Range.Start && other.Range.End <= block.Range.End);
            var next = _blocks.FindIndex(other => other.Range.Start > block.Range.Start);
            _blocks.Insert(next < 0 ? _blocks.Count : next, block);
        }
    }

    /// <summary>
    /// The hashes of what one attempt at a part passes, in order.
    /// </summary>
    internal sealed class Run : IDisposable
    {
        private readonly BlockHashes _owner;
        private readonly IncrementalHash _hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        private long _start;
        private long _position;

        public Run(BlockHashes owner, long position)
        {
            _owner = owner;
            _start = _position = position;
        }

        public void Append(ReadOnlySpan<byte> bytes)
        {
            while (bytes.Length > 0)
            {
                var count = (int)Math.Min(_owner._blockSize - _position % _owner._blockSize, bytes.Length);
                _hash.AppendData(bytes[..count]);
                bytes = bytes[count..];
                _position += count;
                if (_position % _owner._blockSize == 0)
                {
                    EndBlock();
                }
            }
        }

        public void Dispose()
        {
            EndBlock();
            _hash.Dispose();
        }

        private void EndBlock()
        {
            if (_position > _start)
            {
                _owner.Add(new CheckpointHash(new ByteRange(_start, _position - _start), HashOf(_hash)));
                _start = _position;
            }
        }
    }

    /// <summary>
    /// The hash of a block all of whose bytes were given to <paramref name="hash"/>.
    /// </summary>
    public static byte[] HashOf(IncrementalHash hash) => hash.GetHashAndReset().AsSpan(0, CheckpointHash.Size).ToArray();
}
