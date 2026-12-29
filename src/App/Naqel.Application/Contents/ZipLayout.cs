using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace Naqel.Application;

/// <summary>
/// A file or folder in a ZIP file.
/// </summary>
/// <param name="Name">Its path in the ZIP file; a folder's ends with <c>/</c></param>
/// <param name="Size">A file's length, 0 for a folder</param>
/// <param name="Modified">When it last changed, where that's known</param>
internal sealed record ZipEntry(string Name, long Size, DateTimeOffset? Modified)
{
    public bool IsFolder => Name.EndsWith('/');
}

/// <summary>
/// Where everything is in a ZIP file of files that are stored as they are, not compressed: known from their names, sizes and
/// times alone, before any of them is read, so its length is known and it can be read from anywhere. The files' checksums,
/// which aren't, come after each of them and at the end.
/// </summary>
internal sealed class ZipLayout
{
    private const uint Most32 = uint.MaxValue;
    private const ushort Most16 = ushort.MaxValue;
    private const ushort Plain = 20;
    private const ushort Zip64 = 45;
    // Names are UTF-8, and a file's checksum comes after it
    private const ushort Utf8Names = 0x0800;
    private const ushort ChecksumAfter = 0x0008;
    private const ushort MadeOnUnix = 3 << 8;

    private readonly IReadOnlyList<ZipEntry> _entries;
    // Where each entry begins, and where each one's record in the list at the end does
    private readonly long[] _headers;
    private readonly long[] _records;
    private readonly long _list;
    private readonly long _end;

    /// <param name="entries">What's in it, in the order it's to have</param>
    public ZipLayout(IReadOnlyList<ZipEntry> entries)
    {
        _entries = entries;
        _headers = new long[entries.Count];
        _records = new long[entries.Count];
        var position = 0L;
        for (var i = 0; i < entries.Count; i++)
        {
            _headers[i] = position;
            position += HeaderOf(entries[i]).Length + entries[i].Size + ChecksumOf(entries[i], 0).Length;
        }
        _list = position;
        for (var i = 0; i < entries.Count; i++)
        {
            _records[i] = position;
            position += RecordOf(i, 0).Length;
        }
        _end = position;
        Length = _end + End().Length;
    }

    /// <summary>The ZIP file's length.</summary>
    public long Length { get; }

    /// <summary>
    /// What tells this ZIP file from any other: everything in it that's known before the files are read, and
    /// <paramref name="versions"/>, what changes with the content of each.
    /// </summary>
    public string VersionWith(IEnumerable<string> versions)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var (entry, version) in _entries.Zip(versions))
        {
            hash.AppendData(HeaderOf(entry));
            hash.AppendData(Encoding.UTF8.GetBytes(version + "\n"));
        }
        return Convert.ToHexStringLower(hash.GetHashAndReset().AsSpan(0, 16));
    }

    /// <summary>What's at <paramref name="position"/>.</summary>
    public ZipPart PartAt(long position)
    {
        if (position >= _end)
        {
            return new ZipPart(_end, null, _ => End());
        }
        if (position >= _list)
        {
            var record = IndexAt(_records, position);
            return new ZipPart(_records[record], record, checksum => RecordOf(record, checksum), needsChecksum: true);
        }
        var index = IndexAt(_headers, position);
        var entry = _entries[index];
        var content = _headers[index] + HeaderOf(entry).Length;
        return position < content ? new ZipPart(_headers[index], index, _ => HeaderOf(entry))
            : position < content + entry.Size ? new ZipPart(content, index, null)
            : new ZipPart(content + entry.Size, index, checksum => ChecksumOf(entry, checksum), needsChecksum: true);
    }

    // The last that begins at or before the position; none is empty
    private static int IndexAt(long[] starts, long position)
    {
        var index = Array.BinarySearch(starts, position);
        return index >= 0 ? index : ~index - 1;
    }

    private static bool IsLarge(ZipEntry entry) => entry.Size >= Most32;

    private static ushort FlagsOf(ZipEntry entry) => (ushort)(Utf8Names | (entry.Size > 0 ? ChecksumAfter : 0));

    // Its size is there too, though a checksum that comes after needs none, as whoever reads it from start to end couldn't
    // tell otherwise where a file that isn't compressed ends
    private static byte[] HeaderOf(ZipEntry entry)
    {
        var name = Encoding.UTF8.GetBytes(entry.Name);
        var writer = new Writer(30 + name.Length + 40);
        var (time, date) = DosTimeOf(entry.Modified);
        var size = IsLarge(entry) ? Most32 : (uint)entry.Size;
        writer.Add32(0x04034b50).Add16(IsLarge(entry) ? Zip64 : Plain).Add16(FlagsOf(entry)).Add16(0).Add16(time).Add16(date)
            .Add32(0).Add32(size).Add32(size).Add16((ushort)name.Length).Add16((ushort)((IsLarge(entry) ? 20 : 0) + TimeLengthOf(entry))).Add(name);
        if (IsLarge(entry))
        {
            writer.Add16(0x0001).Add16(16).Add64(entry.Size).Add64(entry.Size);
        }
        AddTime(writer, entry);
        return writer.ToArray();
    }

    private static byte[] ChecksumOf(ZipEntry entry, uint checksum)
    {
        if (entry.Size == 0)
        {
            return [];
        }
        var writer = new Writer(24).Add32(0x08074b50).Add32(checksum);
        return (IsLarge(entry) ? writer.Add64(entry.Size).Add64(entry.Size) : writer.Add32((uint)entry.Size).Add32((uint)entry.Size)).ToArray();
    }

    private byte[] RecordOf(int index, uint checksum)
    {
        var entry = _entries[index];
        var name = Encoding.UTF8.GetBytes(entry.Name);
        var far = _headers[index] >= Most32;
        var large = (ushort)((IsLarge(entry) ? 16 : 0) + (far ? 8 : 0));
        var writer = new Writer(46 + name.Length + 48);
        var (time, date) = DosTimeOf(entry.Modified);
        var size = IsLarge(entry) ? Most32 : (uint)entry.Size;
        // What Unix and Windows each call it: a file or folder everyone can read
        var attributes = entry.IsFolder ? 0x41ED0010u : 0x81A40000u;
        writer.Add32(0x02014b50).Add16(MadeOnUnix | Zip64).Add16(large > 0 ? Zip64 : Plain).Add16(FlagsOf(entry)).Add16(0).Add16(time).Add16(date)
            .Add32(checksum).Add32(size).Add32(size).Add16((ushort)name.Length).Add16((ushort)((large > 0 ? 4 + large : 0) + TimeLengthOf(entry)))
            .Add16(0).Add16(0).Add16(0).Add32(attributes).Add32(far ? Most32 : (uint)_headers[index]).Add(name);
        if (large > 0)
        {
            writer.Add16(0x0001).Add16(large);
            if (IsLarge(entry))
            {
                writer.Add64(entry.Size).Add64(entry.Size);
            }
            if (far)
            {
                writer.Add64(_headers[index]);
            }
        }
        AddTime(writer, entry);
        return writer.ToArray();
    }

    private byte[] End()
    {
        var count = _entries.Count;
        var length = _end - _list;
        var writer = new Writer(98);
        if (count >= Most16 || length >= Most32 || _list >= Most32)
        {
            writer.Add32(0x06064b50).Add64(44).Add16(MadeOnUnix | Zip64).Add16(Zip64).Add32(0).Add32(0).Add64(count).Add64(count).Add64(length).Add64(_list)
                .Add32(0x07064b50).Add32(0).Add64(_end).Add32(1);
        }
        return writer.Add32(0x06054b50).Add16(0).Add16(0).Add16((ushort)Math.Min(count, Most16)).Add16((ushort)Math.Min(count, Most16))
            .Add32((uint)Math.Min(length, Most32)).Add32((uint)Math.Min(_list, Most32)).Add16(0).ToArray();
    }

    // To two seconds, in no time zone, which UTC is as good as any for; the exact time comes with it
    private static (ushort Time, ushort Date) DosTimeOf(DateTimeOffset? modified)
    {
        var time = modified?.UtcDateTime ?? default;
        return time.Year switch
        {
            < 1980 => (0, 1 << 5 | 1),
            > 2107 => (23 << 11 | 59 << 5 | 29, 127 << 9 | 12 << 5 | 31),
            _ => ((ushort)(time.Hour << 11 | time.Minute << 5 | time.Second / 2), (ushort)((time.Year - 1980) << 9 | time.Month << 5 | time.Day))
        };
    }

    private static int? UnixTimeOf(ZipEntry entry) => entry.Modified?.ToUnixTimeSeconds() is { } seconds and >= int.MinValue and <= int.MaxValue ? (int)seconds : null;

    private static int TimeLengthOf(ZipEntry entry) => UnixTimeOf(entry) == null ? 0 : 9;

    private static void AddTime(Writer writer, ZipEntry entry)
    {
        if (UnixTimeOf(entry) is { } seconds)
        {
            writer.Add16(0x5455).Add16(5).Add([1]).Add32((uint)seconds);
        }
    }

    private sealed class Writer(int capacity)
    {
        private readonly byte[] _bytes = new byte[capacity];
        private int _length;

        public Writer Add16(int value)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(_bytes.AsSpan(_length), (ushort)value);
            _length += 2;
            return this;
        }

        public Writer Add32(uint value)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(_bytes.AsSpan(_length), value);
            _length += 4;
            return this;
        }

        public Writer Add64(long value)
        {
            BinaryPrimitives.WriteInt64LittleEndian(_bytes.AsSpan(_length), value);
            _length += 8;
            return this;
        }

        public Writer Add(ReadOnlySpan<byte> bytes)
        {
            bytes.CopyTo(_bytes.AsSpan(_length));
            _length += bytes.Length;
            return this;
        }

        public byte[] ToArray() => _bytes[.._length];
    }
}

/// <summary>
/// A piece of a ZIP file: a file's content, or what's written around it.
/// </summary>
/// <param name="start">Where it begins</param>
/// <param name="entry">The entry it's of, or <c>null</c> for the end</param>
/// <param name="write">Writes it, given the entry's checksum, or <c>null</c> for a file's content</param>
/// <param name="needsChecksum">Whether the checksum is in it</param>
internal readonly struct ZipPart(long start, int? entry, Func<uint, byte[]>? write, bool needsChecksum = false)
{
    public long Start => start;

    public int? Entry => entry;

    public Func<uint, byte[]>? Write => write;

    public bool NeedsChecksum => needsChecksum;
}
