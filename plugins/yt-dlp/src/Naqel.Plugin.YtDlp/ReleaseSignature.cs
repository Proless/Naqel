using System.Buffers.Binary;
using System.Security.Cryptography;

namespace Naqel.Plugin.YtDlp;

/// <summary>
/// Checks a release's signature, as GnuPG makes it in a file of its own beside what it signs (OpenPGP, RFC 9580, a
/// version 4 signature with RSA), against the one key it has to be made with. That key comes with the plugin, so a release
/// changed where it's downloaded from is refused, its checksums with it.
/// </summary>
internal static class ReleaseSignature
{
    private const byte BinaryDocument = 0;
    private const byte Rsa = 1;

    /// <summary>yt-dlp's signing key, AC0C BBE6 848D 6A87 3464 AF4E 57CF 6593 3B5A 7581, from <c>public.key</c> in its repository.</summary>
    public const string YtDlpKey =
        """
        -----BEGIN RSA PUBLIC KEY-----
        MIICCgKCAgEA9Kxfc4xjwLdLYZbeQtXm83HAFV+zW9b/nqkI5PlhGXUxE1QoN1gDOZ4AK5R3Zv32as1IDvqQGKwetBinoO331A3/
        ktFxShGXXkS2HgGqqioUom1WpQ47zgTs7bt1utOxyxE0AKgO8Ez7iLdlqpqS+tDSHMq9uy8apoHTd5jb2doizvmz9Jykfwvj4BPR
        +MrcsA2tdszMej5mQp1Tjjrul2RBZnVMcXUPXxQ6nfS3ASmNiwznEmKNbGmNGFomVh7c1aGbtZDs450uRY6v8gRySyJgx+6TcR5u
        7Pz52rq6ZkBbQxa7pLftpYQ56SlJhq/yP9yB6h/1/vZz6EuLoqkOR6W5QfASvuFn6WohIO+S577jj32SDymMl2v9AO0KIzMIDqw/
        PKM0/lQpCpJCfoo12e4BzY5nAWlHSiu3wyBDmCOty8nOkFpBkE4oBX30lF1hwwjvWlzYT93o6hVoBjLQlLK25HCZFrlmO6uQEcv9
        OR20jNyuA1PXqrZ8ZoldVkPJ17iPSYCUEb4eT05J8uS7cas3Jqr1jvU4xwW67NeATxDvX3F8Si/whQW81w0r7wIAK3aqpTKJ3EP8
        onE5Xy+qsyfBChYqlteEDE3QJ+krrmU6HVwk4iJ8KE+1o47hTyinb3x9Rj+G56nc058y8QkgyBLX8nz7CF/vRiOyZJP82Y0CAwEA
        AQ==
        -----END RSA PUBLIC KEY-----
        """;

    /// <summary>Whether <paramref name="signature"/> is one of <paramref name="content"/>, made with <paramref name="key"/> (PEM).</summary>
    public static bool Verify(ReadOnlySpan<byte> content, ReadOnlySpan<byte> signature, string key)
    {
        if (!TryReadPacket(signature, out var packet) || packet.Length < 6 || packet[0] != 4 || packet[1] != BinaryDocument || packet[2] != Rsa)
        {
            return false;
        }
        HashAlgorithmName? named = packet[3] switch { 8 => HashAlgorithmName.SHA256, 9 => HashAlgorithmName.SHA384, 10 => HashAlgorithmName.SHA512, _ => null };
        var hashedLength = 6 + BinaryPrimitives.ReadUInt16BigEndian(packet[4..]);
        if (named is not { } algorithm || packet.Length < hashedLength + 2)
        {
            return false;
        }
        // What isn't signed itself, then the first two bytes of the hash, then the signature, its length in bits before it
        var unsignedLength = 2 + BinaryPrimitives.ReadUInt16BigEndian(packet[hashedLength..]);
        if (packet.Length < hashedLength + unsignedLength + 4)
        {
            return false;
        }
        var rest = packet[(hashedLength + unsignedLength)..];
        var value = rest[4..];
        if (value.Length != (BinaryPrimitives.ReadUInt16BigEndian(rest[2..]) + 7) / 8)
        {
            return false;
        }

        // The content, the part of the signature that's signed too, and how long that is
        Span<byte> trailer = [4, 0xff, 0, 0, 0, 0];
        BinaryPrimitives.WriteInt32BigEndian(trailer[2..], hashedLength);
        using var hash = IncrementalHash.CreateHash(algorithm);
        hash.AppendData(content);
        hash.AppendData(packet[..hashedLength]);
        hash.AppendData(trailer);

        using var rsa = RSA.Create();
        rsa.ImportFromPem(key);
        // Written without its leading zeros, which RSA wants
        Span<byte> padded = new byte[rsa.KeySize / 8];
        if (value.Length > padded.Length)
        {
            return false;
        }
        value.CopyTo(padded[^value.Length..]);
        return rsa.VerifyHash(hash.GetHashAndReset(), padded, algorithm, RSASignaturePadding.Pkcs1);
    }

    // The one packet of the file, a signature, whose header is of the old kind or the new
    private static bool TryReadPacket(ReadOnlySpan<byte> file, out ReadOnlySpan<byte> packet)
    {
        packet = default;
        if (file.Length < 6)
        {
            return false;
        }
        var (start, length) = file[0] switch
        {
            0x88 => (2, file[1]),
            0x89 => (3, BinaryPrimitives.ReadUInt16BigEndian(file[1..])),
            0xc2 when file[1] < 192 => (2, file[1]),
            0xc2 when file[1] < 224 => (3, ((file[1] - 192) << 8) + file[2] + 192),
            _ => (0, 0)
        };
        if (start == 0 || file.Length != start + length)
        {
            return false;
        }
        packet = file[start..];
        return true;
    }
}
