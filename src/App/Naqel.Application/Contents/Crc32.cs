using System.Buffers.Binary;

namespace Naqel.Application;

/// <summary>
/// The CRC-32 of ZIP files (ISO 3309), of content as it passes, and of two pieces of content from theirs, so what was read
/// in pieces needn't be read again.
/// </summary>
internal static class Crc32
{
    private const uint Polynomial = 0xEDB88320;

    // For eight bytes at once: the first table is the usual one, each next one is a byte further
    private static readonly uint[][] Tables = CreateTables();

    // x to the power of 2^n, modulo the polynomial
    private static readonly uint[] Powers = CreatePowers();

    /// <summary>The CRC of content that has <paramref name="crc"/> so far, 0 for none, with <paramref name="content"/> after it.</summary>
    public static uint Append(uint crc, ReadOnlySpan<byte> content)
    {
        crc = ~crc;
        var tables = Tables;
        while (content.Length >= 8)
        {
            var low = BinaryPrimitives.ReadUInt32LittleEndian(content) ^ crc;
            var high = BinaryPrimitives.ReadUInt32LittleEndian(content[4..]);
            crc = tables[7][(byte)low] ^ tables[6][(byte)(low >> 8)] ^ tables[5][(byte)(low >> 16)] ^ tables[4][low >> 24]
                ^ tables[3][(byte)high] ^ tables[2][(byte)(high >> 8)] ^ tables[1][(byte)(high >> 16)] ^ tables[0][high >> 24];
            content = content[8..];
        }
        foreach (var next in content)
        {
            crc = (crc >> 8) ^ tables[0][(byte)(crc ^ next)];
        }
        return ~crc;
    }

    /// <summary>The CRC of content with <paramref name="first"/> followed by <paramref name="secondLength"/> bytes with <paramref name="second"/>.</summary>
    public static uint Combine(uint first, uint second, long secondLength)
    {
        // Each byte after the first content multiplies its remainder by x^8
        var power = 1u << 31;
        for (var (count, bit) = (secondLength, 3); count != 0; count >>= 1, bit++)
        {
            if ((count & 1) != 0)
            {
                power = Multiply(Powers[bit & 31], power);
            }
        }
        return Multiply(power, first) ^ second;
    }

    // The product of two polynomials modulo the CRC's, their highest power in the lowest bit; the first isn't 0
    private static uint Multiply(uint a, uint b)
    {
        var product = 0u;
        for (var bit = 1u << 31; ; bit >>= 1)
        {
            if ((a & bit) != 0)
            {
                product ^= b;
                if ((a & (bit - 1)) == 0)
                {
                    return product;
                }
            }
            b = (b & 1) != 0 ? (b >> 1) ^ Polynomial : b >> 1;
        }
    }

    private static uint[][] CreateTables()
    {
        var tables = new uint[8][];
        for (var table = 0; table < tables.Length; table++)
        {
            tables[table] = new uint[256];
            for (var value = 0u; value < 256; value++)
            {
                var crc = table == 0 ? value : tables[table - 1][value];
                for (var bit = 0; bit < 8; bit++)
                {
                    crc = (crc & 1) != 0 ? (crc >> 1) ^ Polynomial : crc >> 1;
                }
                tables[table][value] = crc;
            }
        }
        return tables;
    }

    private static uint[] CreatePowers()
    {
        var powers = new uint[32];
        powers[0] = 1u << 30;
        for (var n = 1; n < powers.Length; n++)
        {
            powers[n] = Multiply(powers[n - 1], powers[n - 1]);
        }
        return powers;
    }
}
