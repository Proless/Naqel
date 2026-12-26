using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace Naqel;

/// <summary>
/// What an unfinished transfer had already written, so a later run can continue it, even in another process.
/// </summary>
/// <remarks>
/// Get one from <c>TransferOperation.GetCheckpoint</c>, save it with <see cref="Serialize"/>, and continue with
/// <c>TransferBuilder.ResumeFrom</c>. The checkpoint only counts bytes the target is known to have kept, so it
/// may be a little behind; resuming re-sends those bytes. If the source is different content, the content changed since,
/// or the target lost its partial data, the transfer starts over instead.
/// </remarks>
public sealed class TransferCheckpoint
{
    private const string Header = "naqel-checkpoint";
    private const int FormatVersion = 3;
    private const string Null = "-";

    /// <summary>
    /// Creates a checkpoint.
    /// </summary>
    /// <param name="length">The length of the content, or <c>null</c> when it was unknown</param>
    /// <param name="sourceIdentity">The fingerprint of the source's <see cref="SourceInfo.Identity"/>, from <see cref="Fingerprint"/></param>
    /// <param name="sourceVersion">The source's <see cref="SourceInfo.Version"/></param>
    /// <param name="resumeToken">The target's <see cref="ITargetSession.ResumeToken"/></param>
    /// <param name="parts">The parts, in order, covering the content from its first byte to its last without gaps</param>
    /// <param name="hashes">The hashes of what was transferred, when what the target has is to be compared with it later</param>
    /// <exception cref="ArgumentException">The parts don't cover the content exactly once, or a hash is of more than it</exception>
    public TransferCheckpoint(long? length, string? sourceIdentity, string? sourceVersion, string? resumeToken, IEnumerable<CheckpointPart> parts,
        IEnumerable<CheckpointHash>? hashes = null)
    {
        if (length < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(length), length, "The length can't be negative");
        }

        Length = length;
        SourceIdentity = sourceIdentity;
        SourceVersion = sourceVersion;
        ResumeToken = resumeToken;
        Parts = (parts ?? throw new ArgumentNullException(nameof(parts))).ToArray();
        Hashes = hashes?.ToArray();
        CheckCoverage(length, Parts);
        if (Hashes?.FirstOrDefault(hash => hash.Range.Start > length - hash.Length) is { } beyond)
        {
            throw new ArgumentException($"There's a hash of {beyond.Range}, but the content has {length} bytes", nameof(hashes));
        }
    }

    /// <summary>
    /// The length of the content, or <c>null</c> when it was unknown.
    /// </summary>
    public long? Length { get; }

    /// <summary>
    /// A fingerprint of the source's <see cref="SourceInfo.Identity"/>. Resuming only continues when the source still
    /// has the same identity.
    /// </summary>
    public string? SourceIdentity { get; }

    /// <summary>
    /// The <see cref="SourceInfo.Version"/> of the content. Resuming only continues when the source still reports it.
    /// </summary>
    public string? SourceVersion { get; }

    /// <summary>
    /// The target's <see cref="ITargetSession.ResumeToken"/>, which finds the partial data again.
    /// </summary>
    public string? ResumeToken { get; }

    /// <summary>
    /// The parts of the transfer and how much of each was kept.
    /// </summary>
    public IReadOnlyList<CheckpointPart> Parts { get; }

    /// <summary>
    /// The hashes of the content as it passed, in the order of their ranges, which may overlap, for a transfer that reads back
    /// what it wrote (<c>TransferOptions.ReadBack</c>), or <c>null</c> for one that doesn't.
    /// </summary>
    public IReadOnlyList<CheckpointHash>? Hashes { get; }

    /// <summary>
    /// The bytes kept in all parts together.
    /// </summary>
    public long Completed => Parts.Sum(part => part.Completed);

    /// <summary>
    /// Writes the checkpoint as a few lines of text.
    /// </summary>
    public string Serialize()
    {
        var text = new StringBuilder();
        text.Append(Header).Append(' ').Append(FormatVersion.ToString(CultureInfo.InvariantCulture)).Append('\n');
        text.Append("length ").Append(Length is long length ? Number(length) : Null).Append('\n');
        text.Append("identity ").Append(Escape(SourceIdentity)).Append('\n');
        text.Append("version ").Append(Escape(SourceVersion)).Append('\n');
        text.Append("token ").Append(Escape(ResumeToken)).Append('\n');
        foreach (var part in Parts)
        {
            text.Append("part ")
                .Append(Number(part.Range.Start)).Append(' ')
                .Append(part.Range.Length is long partLength ? Number(partLength) : Null).Append(' ')
                .Append(Number(part.Completed)).Append('\n');
        }
        AppendHashes(text);
        return text.ToString();
    }

    // A line for each run of ranges of one length without gaps, as nearly all are, since there can be thousands
    private void AppendHashes(StringBuilder text)
    {
        if (Hashes is not { } hashes)
        {
            return;
        }
        text.Append("hashes ").Append(Number(hashes.Count)).Append('\n');
        for (var i = 0; i < hashes.Count;)
        {
            var (start, length) = (hashes[i].Range.Start, hashes[i].Length);
            var run = new List<byte>();
            var next = start;
            for (; i < hashes.Count && hashes[i].Range.Start == next && hashes[i].Length == length; i++, next += length)
            {
                run.AddRange(hashes[i].Hash.ToArray());
            }
            text.Append("hash ").Append(Number(start)).Append(' ').Append(Number(length)).Append(' ').Append(Convert.ToBase64String(run.ToArray())).Append('\n');
        }
    }

    private static List<CheckpointHash> ParseHashes(IEnumerable<string> lines, long count)
    {
        var hashes = new List<CheckpointHash>();
        foreach (var line in lines)
        {
            var fields = Value(line, "hash").Split(' ');
            if (fields.Length != 3)
            {
                throw new FormatException($"Hashes need a start, a length and their bytes: '{line}'");
            }
            try
            {
                var (start, length, run) = (ParseNumber(fields[0]), ParseNumber(fields[1]), Convert.FromBase64String(fields[2]));
                for (var at = 0; at < run.Length; at += CheckpointHash.Size, start += length)
                {
                    hashes.Add(new CheckpointHash(new ByteRange(start, length), run.AsSpan(at, Math.Min(CheckpointHash.Size, run.Length - at)).ToArray()));
                }
            }
            catch (ArgumentException ex)
            {
                throw new FormatException($"Invalid hashes '{line}': {ex.Message}", ex);
            }
        }
        return hashes.Count == count ? hashes : throw new FormatException($"There are {hashes.Count} hashes, not {count}");
    }

    /// <summary>
    /// Reads a checkpoint written by <see cref="Serialize"/>.
    /// </summary>
    /// <exception cref="FormatException">The text isn't a checkpoint this version can read</exception>
    public static TransferCheckpoint Deserialize(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var lines = text.Split('\n').Select(line => line.TrimEnd('\r')).Where(line => line.Length > 0).ToList();
        if (lines.Count < 5 || lines[0] != $"{Header} {FormatVersion}")
        {
            throw new FormatException($"Not a version {FormatVersion} Naqel checkpoint");
        }

        var length = ParseOptionalNumber(Value(lines[1], "length"));
        var identity = Unescape(Value(lines[2], "identity"));
        var version = Unescape(Value(lines[3], "version"));
        var token = Unescape(Value(lines[4], "token"));
        var parts = new List<CheckpointPart>();
        var hashesAt = lines.FindIndex(line => line.StartsWith("hashes ", StringComparison.Ordinal));
        var hashes = hashesAt < 0 ? null : ParseHashes(lines.Skip(hashesAt + 1), ParseNumber(Value(lines[hashesAt], "hashes")));
        foreach (var line in lines.Take(hashesAt < 0 ? lines.Count : hashesAt).Skip(5))
        {
            var fields = Value(line, "part").Split(' ');
            if (fields.Length != 3)
            {
                throw new FormatException($"A part needs a start, a length and the completed bytes: '{line}'");
            }

            try
            {
                parts.Add(new CheckpointPart(new ByteRange(ParseNumber(fields[0]), ParseOptionalNumber(fields[1])), ParseNumber(fields[2])));
            }
            catch (ArgumentOutOfRangeException ex)
            {
                throw new FormatException($"Invalid part '{line}': {ex.Message}", ex);
            }
        }

        try
        {
            return new TransferCheckpoint(length, identity, version, token, parts, hashes);
        }
        catch (ArgumentException ex)
        {
            throw new FormatException(ex.Message, ex);
        }
    }

    /// <summary>
    /// The fingerprint a checkpoint keeps of a source's <see cref="SourceInfo.Identity"/>: its SHA-256 in hex, so a
    /// URL with credentials in it isn't written to disk. <c>null</c> for no identity.
    /// </summary>
    public static string? Fingerprint(string? identity)
    {
        return identity == null ? null : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)));
    }

    /// <summary>
    /// Checks that the parts cover the content exactly once, in order: otherwise resuming would complete a transfer
    /// with bytes missing or written twice.
    /// </summary>
    private static void CheckCoverage(long? length, IReadOnlyList<CheckpointPart> parts)
    {
        if (parts.Count == 0)
        {
            throw new ArgumentException("A checkpoint needs at least one part", nameof(parts));
        }

        long next = 0;
        for (var i = 0; i < parts.Count; i++)
        {
            var range = parts[i].Range;
            if (range.Start != next)
            {
                throw new ArgumentException($"Part {range} should start at {next}: the parts must be in order, without gaps or overlaps", nameof(parts));
            }
            if (range.Length is not long partLength)
            {
                if (i != parts.Count - 1 || length != null)
                {
                    throw new ArgumentException($"Only the last part of content of unknown length can be open-ended, not {range}", nameof(parts));
                }
                return;
            }
            next += partLength;
        }

        if (length != next)
        {
            throw new ArgumentException($"The parts end at {next}, not at the end of the content", nameof(parts));
        }
    }

    private static string Number(long value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Escape(string? value) => value == null ? Null : "=" + Uri.EscapeDataString(value);

    private static string? Unescape(string value)
    {
        if (value == Null)
        {
            return null;
        }
        if (!value.StartsWith('='))
        {
            throw new FormatException($"Invalid text value '{value}'");
        }
        return Uri.UnescapeDataString(value[1..]);
    }

    private static string Value(string line, string key)
    {
        var prefix = key + " ";
        if (!line.StartsWith(prefix, StringComparison.Ordinal))
        {
            throw new FormatException($"Expected '{key}' but found '{line}'");
        }
        return line[prefix.Length..];
    }

    private static long ParseNumber(string value)
    {
        return long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var number)
            ? number
            : throw new FormatException($"Invalid number '{value}'");
    }

    private static long? ParseOptionalNumber(string value) => value == Null ? null : ParseNumber(value);
}

/// <summary>
/// One part of a <see cref="TransferCheckpoint"/>.
/// </summary>
public sealed class CheckpointPart
{
    /// <summary>
    /// Creates a part.
    /// </summary>
    /// <param name="range">The bytes of the part</param>
    /// <param name="completed">How many bytes from the start of the part the target kept</param>
    public CheckpointPart(ByteRange range, long completed)
    {
        if (completed < 0 || completed > range.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(completed), completed, "The completed bytes must be between 0 and the length of the part");
        }

        Range = range;
        Completed = completed;
    }

    /// <summary>
    /// The bytes of the part.
    /// </summary>
    public ByteRange Range { get; }

    /// <summary>
    /// How many bytes from the start of the part the target kept.
    /// </summary>
    public long Completed { get; }

    /// <summary>
    /// Whether the whole part was kept.
    /// </summary>
    public bool IsComplete => Range.Length == Completed;
}

/// <summary>
/// The hash of a range of the content as it was transferred, to compare what the target has with later.
/// </summary>
public sealed class CheckpointHash
{
    /// <summary>
    /// How many bytes a hash has: the first ones of a SHA-256, as it's there to notice mistakes, not an attacker.
    /// </summary>
    public const int Size = 16;

    /// <summary>
    /// Creates a hash.
    /// </summary>
    /// <param name="range">The bytes it's of, at least one</param>
    /// <param name="hash">The hash</param>
    /// <exception cref="ArgumentException">The range has no length, or the hash isn't <see cref="Size"/> bytes</exception>
    public CheckpointHash(ByteRange range, ReadOnlyMemory<byte> hash)
    {
        if (range.Length is not > 0)
        {
            throw new ArgumentException("A hash is of at least one byte, and of a range that ends", nameof(range));
        }
        if (hash.Length != Size)
        {
            throw new ArgumentException($"A hash has {Size} bytes, not {hash.Length}", nameof(hash));
        }
        Range = range;
        Hash = hash;
    }

    /// <summary>
    /// The bytes it's of.
    /// </summary>
    public ByteRange Range { get; }

    /// <summary>
    /// The first <see cref="Size"/> bytes of the range's SHA-256.
    /// </summary>
    public ReadOnlyMemory<byte> Hash { get; }

    internal long Length => Range.Length!.Value;
}
