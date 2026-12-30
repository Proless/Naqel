using Microsoft.Data.Sqlite;
using Naqel.Data;
using Naqel.Plugins;

namespace Naqel.Application;

/// <summary>
/// The Firefox of the user Naqel runs as, whose cookies it can read, so a site they're signed in to there needs no export.
/// </summary>
/// <remarks>
/// Chrome and those built on it encrypt their cookies on Windows for themselves alone. On a server there's usually no browser.
/// </remarks>
/// <param name="profiles">The folders it can keep its profiles in, one folder each</param>
/// <param name="directory">A folder of Naqel's own to copy its cookies to while they're read</param>
internal sealed class Firefox(IReadOnlyList<string> profiles, string directory)
{
    private const string CookiesName = "cookies.sqlite";

    /// <summary>Where it keeps its profiles on this computer.</summary>
    public static IReadOnlyList<string> ProfileFolders => OperatingSystem.IsWindows() ? OnWindows() : OnLinux();

    /// <summary>Whether it's here, with cookies to read.</summary>
    public bool IsHere => FindCookies() != null;

    /// <summary>
    /// The cookies it has of <paramref name="site"/>, in the profile used last. Of a site that's open in several containers, those
    /// outside any, or else of the container that used it last.
    /// </summary>
    /// <exception cref="IOException">They can't be read</exception>
    public async Task<IReadOnlyList<WebsiteCookie>> ReadAsync(string site, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var file = FindCookies() ?? throw new FileNotFoundException("Firefox has no cookies here");
        // It may be running and writing: a copy is read, with what's not in the database itself yet
        var copy = Path.Combine(directory, Guid.NewGuid().ToString("N"));
        DataFolder.Create(directory);
        DataFolder.Create(copy);
        try
        {
            await CopyAsync(file, Path.Combine(copy, CookiesName), cancellationToken).ConfigureAwait(false);
            if (File.Exists(file + "-wal"))
            {
                await CopyAsync(file + "-wal", Path.Combine(copy, CookiesName + "-wal"), cancellationToken).ConfigureAwait(false);
            }
            return await QueryAsync(Path.Combine(copy, CookiesName), site, now, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is SqliteException or UnauthorizedAccessException)
        {
            throw new IOException($"Firefox's cookies couldn't be read: {ex.Message}", ex);
        }
        finally
        {
            Delete(copy);
        }
    }

    /// <summary>Deletes what a Naqel that was killed left behind.</summary>
    public void CleanUp() => Delete(directory);

    private string? FindCookies() => profiles.Where(Directory.Exists)
        .SelectMany(folder => Directory.EnumerateDirectories(folder))
        .Select(profile => Path.Combine(profile, CookiesName))
        .Where(File.Exists)
        .OrderByDescending(file => File.GetLastWriteTimeUtc(File.Exists(file + "-wal") ? file + "-wal" : file))
        .FirstOrDefault();

    private static async Task<IReadOnlyList<WebsiteCookie>> QueryAsync(string file, string site, DateTimeOffset now, CancellationToken cancellationToken)
    {
        List<(string Container, long Used, WebsiteCookie Cookie)> found = [];
        // Not kept open in a pool, which would keep the file from being deleted
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = file, Mode = SqliteOpenMode.ReadWrite, Pooling = false }.ToString());
        await using (connection.ConfigureAwait(false))
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            var command = connection.CreateCommand();
            await using (command.ConfigureAwait(false))
            {
                // Not those a site has only inside another
                command.CommandText = """
                    SELECT host, path, isSecure, expiry, name, value, originAttributes, lastAccessed FROM moz_cookies
                    WHERE originAttributes = '' OR originAttributes LIKE '^userContextId=%' AND originAttributes NOT LIKE '%partitionKey%'
                    """;
                var row = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                await using (row.ConfigureAwait(false))
                {
                    while (await row.ReadAsync(cancellationToken).ConfigureAwait(false))
                    {
                        var host = row.GetString(0);
                        if (new WebsiteCookie(host, "", "").IsFor(site)
                            && WebsiteCookies.Of(host, host.StartsWith('.'), row.GetString(1), row.GetInt64(2) != 0, row.GetInt64(3), row.GetString(4), row.GetString(5)) is { } cookie && !cookie.HasEnded(now))
                        {
                            found.Add((row.GetString(6), row.GetInt64(7), cookie));
                        }
                    }
                }
            }
        }
        return found.GroupBy(each => each.Container).OrderByDescending(container => container.Key.Length == 0).ThenByDescending(container => container.Max(each => each.Used))
            .FirstOrDefault()?.Select(each => each.Cookie).ToList() ?? [];
    }

    private static async Task CopyAsync(string from, string to, CancellationToken cancellationToken)
    {
        var source = new FileStream(from, new FileStreamOptions { Access = FileAccess.Read, Mode = FileMode.Open, Share = FileShare.ReadWrite | FileShare.Delete, Options = FileOptions.Asynchronous });
        await using (source.ConfigureAwait(false))
        {
            var target = new FileStream(to, new FileStreamOptions { Access = FileAccess.Write, Mode = FileMode.CreateNew, Options = FileOptions.Asynchronous });
            await using (target.ConfigureAwait(false))
            {
                await source.CopyToAsync(target, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private static void Delete(string folder)
    {
        try
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Such as a virus scanner has it open; the next start deletes it
            System.Diagnostics.Trace.TraceWarning($"A copy of Firefox's cookies couldn't be deleted from {folder}: {ex.Message}");
        }
    }

    // The installer's, and the one of the Microsoft Store
    private static string[] OnWindows() =>
    [
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Mozilla", "Firefox", "Profiles"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages", "Mozilla.Firefox_n80bbvh6b1yt2", "LocalCache", "Roaming", "Mozilla", "Firefox", "Profiles")
    ];

    // The system's, a Flatpak and a Snap
    private static string[] OnLinux()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var config = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME") is { Length: > 0 } set ? set : Path.Combine(home, ".config");
        var flatpak = Path.Combine(home, ".var", "app", "org.mozilla.firefox");
        return
        [
            Path.Combine(config, "mozilla", "firefox"), Path.Combine(home, ".mozilla", "firefox"),
            Path.Combine(flatpak, "config", "mozilla", "firefox"), Path.Combine(flatpak, ".mozilla", "firefox"),
            Path.Combine(home, "snap", "firefox", "common", ".mozilla", "firefox")
        ];
    }
}
