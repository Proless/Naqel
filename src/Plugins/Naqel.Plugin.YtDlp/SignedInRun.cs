using System.Text;

namespace Naqel.Plugin.YtDlp;

/// <summary>
/// What one run of yt-dlp signs in with: a file of cookies and one of passwords (<c>.netrc</c>), of every site the user
/// signed in to, in a folder of the run's own that goes with it. On the command line anyone on the computer could read them.
/// </summary>
internal sealed class SignedInRun : IDisposable
{
    private readonly SiteSignIns? _signIns;
    private readonly IReadOnlyList<(string Site, string Text, IReadOnlyList<SiteCookie> Cookies)> _renewable = [];
    private readonly PrivateFolder? _folder;
    private readonly string? _cookies;

    private SignedInRun()
    {
    }

    private SignedInRun(SiteSignIns signIns, IReadOnlyList<SiteSignIn> each, PrivateFolder folder, string? cookies)
    {
        _signIns = signIns;
        _folder = folder;
        _cookies = cookies;
        // A browser's are renewed there
        _renewable = [.. each.Where(signIn => signIn is { Cookies: not null, Browser: null }).Select(signIn => (signIn.Site, signIn.Cookies!, SiteCookie.Parse(signIn.Cookies!, signIn.Site)))];
    }

    /// <summary>A run that signs in nowhere.</summary>
    public static SignedInRun SignedOut { get; } = new();

    /// <summary>yt-dlp's arguments that have it sign in.</summary>
    public IReadOnlyList<string> Arguments { get; private init; } = [];

    /// <summary>Writes what <paramref name="each"/> signs in with into a folder of the run's own in <paramref name="directory"/>.</summary>
    public static async Task<SignedInRun> StartAsync(SiteSignIns signIns, IReadOnlyList<SiteSignIn> each, YtDlpSites sites, string directory, CancellationToken cancellationToken)
    {
        var folder = PrivateFolder.In(directory);
        try
        {
            List<string> arguments = [];
            string? file = null;
            // Of one that two sites' have, the later's
            var cookies = each.Where(signIn => signIn.Cookies != null).SelectMany(signIn => SiteCookie.Parse(signIn.Cookies!, signIn.Site))
                .GroupBy(cookie => (cookie.Domain, cookie.Path, cookie.Name)).Select(same => same.Last()).ToList();
            if (cookies.Count > 0)
            {
                file = await folder.WriteAsync("cookies.txt", SiteCookie.ToText(cookies), cancellationToken).ConfigureAwait(false);
                arguments.AddRange(["--cookies", file]);
            }
            var logins = new StringBuilder();
            foreach (var signIn in each.Where(signIn => signIn is { User: not null, Password: not null }))
            {
                foreach (var machine in sites.LoginsFor(signIn.Site))
                {
                    logins.Append("machine ").Append(machine).Append(" login ").Append(Quoted(signIn.User!)).Append(" password ").Append(Quoted(signIn.Password!)).Append('\n');
                }
            }
            if (logins.Length > 0)
            {
                var netrc = await folder.WriteAsync("netrc", logins.ToString(), cancellationToken).ConfigureAwait(false);
                arguments.AddRange(["--netrc", "--netrc-location", netrc]);
            }
            return new SignedInRun(signIns, each, folder, file) { Arguments = arguments };
        }
        catch
        {
            folder.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Keeps the cookies the sites renewed, once yt-dlp ended by itself: one that's stopped may have been writing them.
    /// </summary>
    public async Task EndedAsync(CancellationToken cancellationToken)
    {
        if (_cookies == null || _renewable.Count == 0 || !File.Exists(_cookies))
        {
            return;
        }
        var after = await File.ReadAllTextAsync(_cookies, cancellationToken).ConfigureAwait(false);
        foreach (var (site, text, before) in _renewable)
        {
            var renewed = SiteCookie.Renewed(before, SiteCookie.Parse(after, site));
            // One that has none left would be signed out for good
            if (renewed.Any(cookie => cookie.IsFor(site)) && !renewed.ToHashSet().SetEquals(before))
            {
                await _signIns!.RenewAsync(site, text, SiteCookie.ToText(renewed), cancellationToken).ConfigureAwait(false);
            }
        }
    }

    public void Dispose() => _folder?.Dispose();

    // As Python's netrc reads it: in quotes, a backslash before a quote or another
    private static string Quoted(string text) => $"\"{text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal)}\"";
}

/// <summary>
/// A folder only Naqel's user can look into, which goes, with what's in it, when it's disposed of.
/// </summary>
internal sealed class PrivateFolder : IDisposable
{
    private readonly string _path;

    private PrivateFolder(string path)
    {
        _path = path;
    }

    /// <summary>A new one in <paramref name="directory"/>.</summary>
    public static PrivateFolder In(string directory)
    {
        var path = Path.Combine(directory, Guid.NewGuid().ToString("N"));
        if (OperatingSystem.IsWindows())
        {
            // The plugin's data is in the user's own folder there
            Directory.CreateDirectory(path);
        }
        else
        {
            Directory.CreateDirectory(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
        return new PrivateFolder(path);
    }

    /// <summary>A file's path in it.</summary>
    public string PathOf(string name) => Path.Combine(_path, name);

    /// <summary>Writes a file in it only Naqel's user can read, in UTF-8.</summary>
    /// <returns>Its path</returns>
    public async Task<string> WriteAsync(string name, string text, CancellationToken cancellationToken)
    {
        var file = PathOf(name);
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None, Options = FileOptions.Asynchronous };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }
        var writer = new StreamWriter(file, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), options);
        await using (writer.ConfigureAwait(false))
        {
            await writer.WriteAsync(text.AsMemory(), cancellationToken).ConfigureAwait(false);
        }
        return file;
    }

    public void Dispose()
    {
        if (Delete() != null)
        {
            _ = DeleteLaterAsync();
        }
    }

    // Something may have it open for a moment, such as a virus scanner that reads what was just written, on Windows
    private async Task DeleteLaterAsync()
    {
        Exception? problem = null;
        for (var wait = TimeSpan.FromMilliseconds(100); wait < TimeSpan.FromSeconds(10); wait *= 2)
        {
            await Task.Delay(wait).ConfigureAwait(false);
            problem = Delete();
            if (problem == null)
            {
                return;
            }
        }
        // One yt-dlp left running still has open; the next start deletes it
        System.Diagnostics.Trace.TraceWarning($"What yt-dlp signed in with couldn't be deleted: {problem?.Message}");
    }

    // Why it couldn't, or null once it's gone
    private Exception? Delete()
    {
        try
        {
            Directory.Delete(_path, recursive: true);
            return null;
        }
        catch (DirectoryNotFoundException)
        {
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return ex;
        }
    }
}
