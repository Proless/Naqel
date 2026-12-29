using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Naqel.Contracts;

namespace Naqel.Application;

/// <summary>
/// Which files and folders of a location go together into a ZIP file, each kept in a small file of its own, so reading it goes
/// on after a restart. The same ones are always the same archive.
/// </summary>
/// <param name="directory">Where they're kept</param>
/// <param name="time">The clock</param>
internal sealed class LocationArchives(string directory, TimeProvider time)
{
    private static readonly TimeSpan Unused = TimeSpan.FromDays(7);

    /// <summary>Keeps one, and forgets those nobody has read for a week.</summary>
    /// <param name="location">The location's name</param>
    /// <param name="paths">What goes into it; what's in a folder that does goes with that</param>
    public async Task<KeptArchive> CreateAsync(string location, IEnumerable<string> paths)
    {
        var all = paths.ToHashSet(StringComparer.Ordinal);
        string[] apart = [.. all.Where(path => !FoldersOf(path).Any(all.Contains)).Order(StringComparer.Ordinal)];
        // Neither a location's name nor a path has a line break or a null character
        var id = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\0', [location, .. apart]))).AsSpan(0, 16));
        var archive = new KeptArchive(id, location, apart);
        Directory.CreateDirectory(directory);
        ForgetUnused();
        var written = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".new");
        await File.WriteAllBytesAsync(written, JsonSerializer.SerializeToUtf8Bytes(archive, NaqelJson.Options)).ConfigureAwait(false);
        File.SetLastWriteTimeUtc(written, time.GetUtcNow().UtcDateTime);
        File.Move(written, PathOf(id), overwrite: true);
        return archive;
    }

    /// <summary>The archive <paramref name="id"/> of the location <paramref name="location"/>, which is used again with this.</summary>
    /// <exception cref="NaqelException">There's none</exception>
    public async Task<KeptArchive> GetAsync(string location, string id)
    {
        // It's a file's name, so it's never one of anything else
        if (id is { Length: 32 } && id.All(char.IsAsciiHexDigitLower))
        {
            try
            {
                var path = PathOf(id);
                if (JsonSerializer.Deserialize<KeptArchive>(await File.ReadAllBytesAsync(path).ConfigureAwait(false), NaqelJson.Options) is { } kept && kept.Location == location)
                {
                    File.SetLastWriteTimeUtc(path, time.GetUtcNow().UtcDateTime);
                    return kept;
                }
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException or JsonException)
            {
                // There's none
            }
        }
        throw Errors.NotFound("locations.archiveNotFound", ("id", id));
    }

    private void ForgetUnused()
    {
        var before = time.GetUtcNow() - Unused;
        foreach (var file in new DirectoryInfo(directory).EnumerateFiles().Where(file => file.LastWriteTimeUtc < before))
        {
            try
            {
                file.Delete();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Trace.TraceWarning($"{file.FullName}, which isn't used any more, couldn't be deleted: {ex.Message}");
            }
        }
    }

    private static IEnumerable<string> FoldersOf(string path)
    {
        for (var slash = path.LastIndexOf('/'); slash > 0; slash = path.LastIndexOf('/', slash - 1))
        {
            yield return path[..slash];
        }
    }

    private string PathOf(string id) => Path.Combine(directory, id + ".json");
}

/// <summary>
/// What's kept of an archive.
/// </summary>
internal sealed record KeptArchive(string Id, string Location, IReadOnlyList<string> Paths);
