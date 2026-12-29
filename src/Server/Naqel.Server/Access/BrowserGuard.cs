using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.FileProviders;

namespace Naqel.Server.Access;

/// <summary>
/// Keeps other web pages the user has open from using the server through their browser: a change, or the events, asked for
/// by a page of another site is refused; and while the server has no password, so is a request by a name that isn't its own,
/// as a page has when its site's name was made to lead here. The web UI can't be shown inside another page, and runs and loads
/// only what's the server's own.
/// </summary>
internal static partial class BrowserGuard
{
    // Names that only a local network has, so that no page elsewhere can have one
    private static readonly string[] LocalSuffixes = [".localhost", ".local", ".lan", ".home", ".home.arpa", ".internal"];

    public static void UseBrowserGuard(this WebApplication app)
    {
        var policy = new ContentPolicy(app.Environment.WebRootFileProvider);
        // Once it's set, whichever hosts it names are the ones taken, which the framework checks itself
        var hostsSet = !string.IsNullOrWhiteSpace(app.Configuration["AllowedHosts"]);
        var desktop = app.Services.GetService<DesktopAccess>();
        app.Use(async (context, next) =>
        {
            // As it starts, as an error's answer begins with no headers
            context.Response.OnStarting(() =>
            {
                var headers = context.Response.Headers;
                headers.ContentSecurityPolicy = policy.Value;
                headers.XFrameOptions = "DENY";
                headers.XContentTypeOptions = "nosniff";
                headers["Referrer-Policy"] = "same-origin";
                return Task.CompletedTask;
            });
            var refused = !hostsSet && desktop == null && !IsLocal(context.Request.Host.Host) && !app.Services.GetRequiredService<ServerAccess>().PasswordSet
                ? $"This Naqel Server has no password, so it can only be opened by its IP address or a local name, not as {context.Request.Host.Host}. Set a password, or name the host in NAQEL_ALLOWEDHOSTS."
                : IsFromElsewhere(context.Request) ? "Another website asked for this, which only Naqel's own pages and apps may do" : null;
            if (refused == null)
            {
                await next(context).ConfigureAwait(false);
                return;
            }
            await TypedResults.Problem(new ProblemDetails { Status = StatusCodes.Status403Forbidden, Detail = refused }).ExecuteAsync(context).ConfigureAwait(false);
        });
    }

    /// <summary>Whether a name is an address or one that only a local network gives.</summary>
    internal static bool IsLocal(string host)
    {
        var name = host.TrimEnd('.');
        return IPAddress.TryParse(name.Trim('[', ']'), out _) || !name.Contains('.', StringComparison.Ordinal)
            || LocalSuffixes.Any(suffix => name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase));
    }

    // A page can read nothing of another site, so only what changes something matters, and the events, which a WebSocket
    // hands to any page. A key in Authorization is never sent by a page that wasn't given it, and other apps send no origin
    private static bool IsFromElsewhere(HttpRequest request)
    {
        var reads = HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method) || HttpMethods.IsOptions(request.Method);
        if ((reads && !request.Path.StartsWithSegments($"/api/{NaqelServer.ApiVersion}/events", StringComparison.OrdinalIgnoreCase))
            || request.Headers.Authorization.ToString().StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        // The browser's own word, which holds behind a proxy too; it gives it only over HTTPS and on this computer
        if (request.Headers["Sec-Fetch-Site"].ToString() is { Length: > 0 } site)
        {
            return site is not ("same-origin" or "none");
        }
        var origin = request.Headers.Origin.ToString();
        return origin.Length > 0 && !(Uri.TryCreate(origin, UriKind.Absolute, out var from)
            && from.Host.Equals(request.Host.Host, StringComparison.OrdinalIgnoreCase)
            && from.Port == (request.Host.Port ?? (from.Scheme == Uri.UriSchemeHttps ? 443 : 80)));
    }

    /// <summary>
    /// What the web UI's page may run and load: the server's own files, pictures and styles written in the page, and the
    /// scripts in <c>index.html</c> itself, each by its hash.
    /// </summary>
    private sealed partial class ContentPolicy(IFileProvider files)
    {
        private (DateTimeOffset Modified, string Value)? _kept;

        public string Value
        {
            get
            {
                var page = files.GetFileInfo("index.html");
                var modified = page.Exists ? page.LastModified : default;
                if (_kept is { } kept && kept.Modified == modified)
                {
                    return kept.Value;
                }
                var value = "default-src 'self'; script-src 'self'" + (page.Exists ? HashesOf(page) : "")
                    + "; style-src 'self' 'unsafe-inline'; img-src 'self' data: blob:; font-src 'self' data:"
                    + "; object-src 'none'; base-uri 'self'; form-action 'self'; frame-ancestors 'none'";
                _kept = (modified, value);
                return value;
            }
        }

        private static string HashesOf(IFileInfo page)
        {
            using var reader = new StreamReader(page.CreateReadStream());
            // A browser reads every line ending as \n before it hashes
            var html = reader.ReadToEnd().ReplaceLineEndings("\n");
            return string.Concat(InlineScript().Matches(html).Select(script =>
                $" 'sha256-{Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(script.Groups[1].Value)))}'"));
        }

        [GeneratedRegex("<script>(.*?)</script>", RegexOptions.Singleline)]
        private static partial Regex InlineScript();
    }
}
