using System.Collections.Concurrent;

namespace Naqel.Application;

/// <summary>
/// A folder of a location as a ZIP file, made as it's read, from anywhere in it.
/// </summary>
/// <param name="layout">Where everything is in it</param>
/// <param name="entries">What's in it, as <paramref name="layout"/> has it</param>
/// <param name="checksums">What's known already of the files' checksums, by those who read the same ZIP file before</param>
/// <param name="open">Reads a file of it, by its index</param>
/// <param name="seekable">Whether it can be read from anywhere, as the files' versions are known</param>
internal sealed class ZipContentStream(ZipLayout layout, IReadOnlyList<ZipEntry> entries, ZipChecksums checksums, Func<int, FileReader> open, bool seekable)
    : ContentStream(layout.Length, seekable)
{
    // The file that's read now
    private (int Entry, FileReader Reader)? _file;
    // What's written around the files that was read last, as it's often read in pieces
    private (long Start, byte[] Bytes) _written = (-1, []);
    // The checksum of the block that's read now, as long as it's read from its start on
    private (int Entry, long Next, uint Checksum) _block = (-1, 0, 0);

    protected override async ValueTask<int> ReadAtAsync(long position, Memory<byte> buffer, CancellationToken cancellationToken)
    {
        var part = layout.PartAt(position);
        if (part.Write is not { } write)
        {
            return await ReadFileAsync(part.Entry!.Value, position - part.Start, buffer, cancellationToken).ConfigureAwait(false);
        }
        if (_written.Start != part.Start)
        {
            var checksum = part is { NeedsChecksum: true, Entry: { } entry } ? await ChecksumOfAsync(entry, cancellationToken).ConfigureAwait(false) : 0;
            _written = (part.Start, write(checksum));
        }
        var rest = _written.Bytes.AsMemory((int)(position - part.Start));
        var count = Math.Min(rest.Length, buffer.Length);
        rest[..count].CopyTo(buffer);
        return count;
    }

    private async ValueTask<int> ReadFileAsync(int entry, long offset, Memory<byte> buffer, CancellationToken cancellationToken)
    {
        if (_file?.Entry != entry)
        {
            await CloseAsync().ConfigureAwait(false);
            _file = (entry, open(entry));
        }
        var end = ZipChecksums.EndOfBlock(offset, entries[entry].Size);
        var read = await _file.Value.Reader.ReadAsync(offset, buffer[..(int)Math.Min(buffer.Length, end - offset)], cancellationToken).ConfigureAwait(false);
        if (offset % ZipChecksums.BlockLength == 0)
        {
            _block = (entry, offset, 0);
        }
        if (_block.Entry == entry && _block.Next == offset)
        {
            _block = (entry, offset + read, Crc32.Append(_block.Checksum, buffer.Span[..read]));
            if (_block.Next == end)
            {
                checksums.Set(entry, offset / ZipChecksums.BlockLength, _block.Checksum);
            }
        }
        return read;
    }

    // The checksum of a file, whose blocks that weren't read, or not from their start on, are read for it
    private async Task<uint> ChecksumOfAsync(int entry, CancellationToken cancellationToken)
    {
        var checksum = 0u;
        var size = entries[entry].Size;
        byte[]? buffer = null;
        for (var start = 0L; start < size; start += ZipChecksums.BlockLength)
        {
            var end = ZipChecksums.EndOfBlock(start, size);
            while (checksums.Get(entry, start / ZipChecksums.BlockLength) is null)
            {
                buffer ??= new byte[81920];
                for (var offset = start; offset < end;)
                {
                    offset += await ReadFileAsync(entry, offset, buffer, cancellationToken).ConfigureAwait(false);
                }
            }
            checksum = Crc32.Combine(checksum, checksums.Get(entry, start / ZipChecksums.BlockLength)!.Value, end - start);
        }
        return checksum;
    }

    protected override async ValueTask CloseAsync()
    {
        if (_file is { } file)
        {
            _file = null;
            await file.Reader.DisposeAsync().ConfigureAwait(false);
        }
    }
}

/// <summary>
/// The checksums of the files in a ZIP file, block by block, so going on with it in the middle of a large file, or at the
/// list of all of them at its end, needn't read again what was read before.
/// </summary>
internal sealed class ZipChecksums
{
    /// <summary>How much of a file has a checksum of its own.</summary>
    public const int BlockLength = 16 * 1024 * 1024;

    private readonly ConcurrentDictionary<(int Entry, long Block), uint> _blocks = new();

    /// <summary>Where the block with what's at <paramref name="offset"/> ends in a file of <paramref name="size"/> bytes.</summary>
    public static long EndOfBlock(long offset, long size) => Math.Min(size, (offset / BlockLength + 1) * BlockLength);

    public uint? Get(int entry, long block) => _blocks.TryGetValue((entry, block), out var checksum) ? checksum : null;

    public void Set(int entry, long block, uint checksum) => _blocks[(entry, block)] = checksum;
}

/// <summary>
/// The checksums of the ZIP files read last, each by its version.
/// </summary>
internal sealed class ZipChecksumCache
{
    private const int Most = 16;

    private readonly Lock _lock = new();
    // The latest last
    private readonly List<(string Version, ZipChecksums Checksums)> _all = [];

    public ZipChecksums Of(string version)
    {
        lock (_lock)
        {
            var index = _all.FindIndex(known => known.Version == version);
            var found = index >= 0 ? _all[index] : (version, new ZipChecksums());
            if (index >= 0)
            {
                _all.RemoveAt(index);
            }
            else if (_all.Count == Most)
            {
                _all.RemoveAt(0);
            }
            _all.Add(found);
            return found.Item2;
        }
    }
}
