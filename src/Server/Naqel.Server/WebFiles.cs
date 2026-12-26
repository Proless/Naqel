using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Net.Http.Headers;

namespace Naqel.Server;

/// <summary>
/// Serves the web UI's files, each as the compressed copy next to it where there's one the browser takes: publishing the
/// server makes them (<c>index.js.br</c>, <c>index.js.gz</c>), about a fifth of the size with Brotli. The desktop app's files have
/// none, as they never leave the computer.
/// </summary>
internal static class WebFiles
{
    // The smallest first, chosen where the browser takes several equally
    private static readonly (string Encoding, string Extension)[] Encodings = [("br", ".br"), ("gzip", ".gz")];

    /// <summary>
    /// Serves the web root's files, open to anyone like any web page; what they show comes from the API, which isn't.
    /// </summary>
    public static void UseWebFiles(this WebApplication app)
    {
        var files = app.Environment.WebRootFileProvider;
        app.Use((context, next) =>
        {
            var request = context.Request;
            if ((HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method)) && request.Path.Value is { Length: > 1 } path)
            {
                var copies = Encodings.Where(copy => files.GetFileInfo(path + copy.Extension).Exists).ToList();
                if (copies.Count > 0)
                {
                    // Whatever is sent, a cache on the way must not hand it to a browser that takes something else
                    context.Response.Headers.Append(HeaderNames.Vary, HeaderNames.AcceptEncoding);
                    var accepted = request.GetTypedHeaders().AcceptEncoding;
                    // Without a quality a browser takes it fully, and with 0 not at all
                    double QualityOf(string encoding) => accepted
                        .Where(value => value.Value.Equals(encoding, StringComparison.OrdinalIgnoreCase))
                        .Select(value => value.Quality ?? 1).FirstOrDefault();
                    var best = copies.MaxBy(copy => QualityOf(copy.Encoding));
                    if (QualityOf(best.Encoding) > 0)
                    {
                        request.Path = path + best.Extension;
                    }
                }
            }
            return next(context);
        });
        app.UseStaticFiles(new StaticFileOptions
        {
            ContentTypeProvider = new CopiedTypes(),
            OnPrepareResponse = file =>
            {
                var response = file.Context.Response;
                if (EncodingOf(file.File.Name) is { } encoding)
                {
                    response.Headers.ContentEncoding = encoding;
                }
                // Vite names its assets by their content, so they never change and are kept for good
                if (file.Context.Request.Path.StartsWithSegments("/assets", StringComparison.Ordinal))
                {
                    response.Headers.CacheControl = "public, max-age=31536000, immutable";
                }
            }
        });
    }

    private static string? EncodingOf(string name) =>
        Encodings.FirstOrDefault(copy => name.EndsWith(copy.Extension, StringComparison.Ordinal)).Encoding;

    /// <summary>The types of files by their names, a compressed copy's being its file's.</summary>
    private sealed class CopiedTypes : IContentTypeProvider
    {
        private readonly FileExtensionContentTypeProvider _types = new();

        public bool TryGetContentType(string subpath, [System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out string contentType) =>
            _types.TryGetContentType(EncodingOf(subpath) is null ? subpath : Path.ChangeExtension(subpath, null), out contentType);
    }
}
