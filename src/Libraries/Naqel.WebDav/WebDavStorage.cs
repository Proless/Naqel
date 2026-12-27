using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Linq;
using Naqel.Http;
using Naqel.Storage;

namespace Naqel.WebDav;

/// <summary>
/// A folder on a WebDAV server as a storage, such as Nextcloud, ownCloud, a NAS or a hosting provider: listed and
/// described with <c>PROPFIND</c>, read with <c>GET</c> in resumable byte ranges, written with <c>PUT</c>, its folders made
/// with <c>MKCOL</c>, and deleted and moved on the server, which also copies a file from another folder of the same user's on it.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>Paths keep their case, as most servers do; an item's <see cref="StorageItem.Version"/> is its ETag.</item>
/// <item>A folder is asked for with its <c>/</c>, and a path the server says is a folder by redirecting to it with its
/// <c>/</c> is asked again that way, as a redirect drops the credentials.</item>
/// <item>A file is uploaded under a name of its own (<see cref="StorageFileNames"/>), which isn't listed, and takes the one
/// asked for with a <c>MOVE</c> once it's whole.</item>
/// <item>What another request has locked for a moment, as some servers do with a folder two make at once, is asked for
/// again.</item>
/// </list>
/// </remarks>
public sealed class WebDavStorage : IStorage, IStorageDelete, IStorageMove, IStorageFolders, IStorageDetails
{
    private static readonly XNamespace Dav = "DAV:";
    private static readonly HttpMethod PropFind = new("PROPFIND");
    private static readonly HttpMethod MakeCollection = new("MKCOL");
    private static readonly HttpMethod Move = new("MOVE");
    private static readonly HttpMethod Copy = new("COPY");

    // 423, which .NET Framework has no name for, and how often it's asked again then: for about a second and a half
    private const HttpStatusCode Locked = (HttpStatusCode)423;
    private const int MostTriesLocked = 11;

    // Only what an item needs, so servers don't compute properties no one reads, such as quotas
    private const string Properties =
        "<?xml version=\"1.0\" encoding=\"utf-8\"?><d:propfind xmlns:d=\"DAV:\"><d:prop><d:resourcetype/><d:getcontentlength/>" +
        "<d:getlastmodified/><d:getetag/></d:prop></d:propfind>";

    /// <summary>
    /// The folder at <paramref name="root"/> on a WebDAV server as a storage, asked with <paramref name="transport"/>,
    /// which signs in, such as with <see cref="HttpTransport.BasicAuthentication"/>, or with the shared transport.
    /// </summary>
    /// <param name="root">The folder's http or https URL, such as <c>https://cloud.example.com/remote.php/dav/files/me/</c></param>
    /// <param name="transport">What sends the requests</param>
    /// <exception cref="ArgumentException"><paramref name="root"/> isn't an absolute http or https URL</exception>
    public WebDavStorage(Uri root, HttpTransport? transport = null)
    {
        ArgumentNullException.ThrowIfNull(root);
        if (!root.IsAbsoluteUri || !(root.Scheme == Uri.UriSchemeHttp || root.Scheme == Uri.UriSchemeHttps))
        {
            throw new ArgumentException($"'{root}' isn't an absolute http or https URL", nameof(root));
        }
        Root = EndsWithSlash(root.AbsolutePath) ? root : new Uri(root.GetLeftPart(UriPartial.Path) + "/" + root.Query);
        Transport = transport ?? HttpTransport.Default;
    }

    /// <summary>
    /// The folder's URL, ending with <c>/</c>.
    /// </summary>
    public Uri Root { get; }

    /// <summary>
    /// What sends the requests.
    /// </summary>
    public HttpTransport Transport { get; }

    /// <inheritdoc />
    public StorageCapabilities Capabilities { get; } = new();

    /// <summary>
    /// The URL of the item at <paramref name="path"/>, with a <c>/</c> at its end for a folder.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="path"/> isn't a relative path</exception>
    public Uri UriOf(string path, bool folder = false)
    {
        var segments = RelativePath.Split(path);
        if (segments.Count == 0)
        {
            return Root;
        }
        return new Uri(Root, string.Join("/", segments.Select(Uri.EscapeDataString)) + (folder ? "/" : ""));
    }

    /// <inheritdoc />
    public async Task<StorageItem?> GetAsync(string path, CancellationToken cancellationToken)
    {
        var items = await FindAsync(path, depth: 0, TransferSide.Source, cancellationToken).ConfigureAwait(false);
        return items?.FirstOrDefault(item => item.Path == path);
    }

    /// <inheritdoc />
    public async IAsyncEnumerable<StorageItem> ListAsync(string folder, bool recursive, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var found = await GetAsync(folder, cancellationToken).ConfigureAwait(false);
        if (found is not { IsFolder: true })
        {
            throw new TransferException($"There's no folder '{folder}' in {Root}", TransferErrorKind.NotFound, side: TransferSide.Source);
        }

        // Depth first, in name order, as a folder storage lists: a folder comes right before what's in it. Each folder
        // is asked for its own items, as many servers refuse to list a whole tree at once.
        var pending = new Stack<StorageItem>();
        await PushChildrenAsync(pending, found.Path, cancellationToken).ConfigureAwait(false);
        while (pending.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var item = pending.Pop();
            yield return item;
            if (item.IsFolder && recursive)
            {
                await PushChildrenAsync(pending, item.Path, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private async Task PushChildrenAsync(Stack<StorageItem> pending, string folder, CancellationToken cancellationToken)
    {
        var items = await FindAsync(folder, depth: 1, TransferSide.Source, cancellationToken).ConfigureAwait(false)
            ?? throw new TransferException($"There's no folder '{folder}' in {Root}", TransferErrorKind.NotFound, side: TransferSide.Source);
        var children = items.Where(item => item.Path != folder && (item.IsFolder || !StorageFileNames.IsPartial(item.Name))).OrderBy(item => item.Name, StringComparer.Ordinal).ToList();
        for (var i = children.Count - 1; i >= 0; i--)
        {
            pending.Push(children[i]);
        }
    }

    /// <inheritdoc />
    public ITransferSource OpenRead(StorageItem file)
    {
        ArgumentNullException.ThrowIfNull(file);
        return new WebDavSource(this, file.Path, Transport.Get(UriOf(file.Path), new HttpSourceOptions { Name = file.Name }));
    }

    /// <inheritdoc />
    public ITransferTarget OpenWrite(string path, WriteMode mode, SourceInfo? info)
    {
        var safe = SafePath(path);
        if (safe.Length == 0)
        {
            throw new ArgumentException("A file needs a path", nameof(path));
        }
        return new WebDavTarget(this, safe, mode);
    }

    // The quota of the folder, as RFC 4331 has servers say it
    private const string QuotaProperties =
        "<?xml version=\"1.0\" encoding=\"utf-8\"?><d:propfind xmlns:d=\"DAV:\"><d:prop><d:quota-available-bytes/><d:quota-used-bytes/></d:prop></d:propfind>";

    /// <inheritdoc />
    /// <remarks>
    /// The folder on the server, and its quota where the server says it (RFC 4331) and there's a limit.
    /// </remarks>
    public async Task<StorageDetails> GetDetailsAsync(CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(PropFind, Root) { Content = new StringContent(QuotaProperties, Encoding.UTF8, "application/xml") };
        request.Headers.Add("Depth", "0");
        using var response = await Transport.SendAsync(request, TransferSide.Target, cancellationToken).ConfigureAwait(false);
        if ((int)response.StatusCode != 207)
        {
            throw Failure(response, TransferSide.Target);
        }
#if NET8_0_OR_GREATER
        var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
#else
        var body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
#endif
        XDocument document;
        try
        {
            document = XDocument.Parse(body);
        }
        catch (XmlException ex)
        {
            throw new TransferException($"The server's answer isn't XML: {ex.Message}", TransferErrorKind.Protocol, side: TransferSide.Target, innerException: ex);
        }
        long? Bytes(string name) =>
            document.Descendants(Dav + "propstat")
                .Where(propstat => propstat.Element(Dav + "status")?.Value.Contains(" 200 ") != false)
                .SelectMany(propstat => propstat.Descendants(Dav + name))
                .Select(element => long.TryParse(element.Value.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value) ? value : (long?)null)
                .FirstOrDefault();
        // Nextcloud says a negative number for no limit, or one it doesn't know
        var available = Bytes("quota-available-bytes") is long left and >= 0 ? left : (long?)null;
        var path = Uri.UnescapeDataString(Root.AbsolutePath).TrimEnd('/');
        return new StorageDetails
        {
            Path = path.Length == 0 ? "/" : path,
            // Without the user's name and password, which a URL can have
            Backend = $"{Root.Scheme}://{Root.Authority}",
            BackendType = "WebDAV",
            Available = available,
            Total = available + (Bytes("quota-used-bytes") is long used and >= 0 ? used : null)
        };
    }

    /// <inheritdoc />
    public async Task DeleteAsync(StorageItem item, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.Path.Length == 0)
        {
            throw new TransferException("The storage's own folder can't be deleted", TransferErrorKind.Unsupported, side: TransferSide.Target);
        }
        using var response = await ChangeAsync(() => new HttpRequestMessage(HttpMethod.Delete, UriOf(item.Path, item.IsFolder)), cancellationToken).ConfigureAwait(false);
        // One that's gone already is deleted too
        if (!response.IsSuccessStatusCode && response.StatusCode != HttpStatusCode.NotFound)
        {
            throw Failure(response, TransferSide.Target);
        }
    }

    /// <inheritdoc />
    public async Task<StorageItem> CreateFolderAsync(string path, CancellationToken cancellationToken)
    {
        var folder = SafePath(path);
        if (folder.Length == 0 || await GetAsync(folder, cancellationToken).ConfigureAwait(false) != null)
        {
            throw new TransferException($"There's something at '{folder}' already", TransferErrorKind.AlreadyExists, side: TransferSide.Target);
        }
        await MakeFoldersAsync(folder, cancellationToken).ConfigureAwait(false);
        return await GetAsync(folder, cancellationToken).ConfigureAwait(false)
            ?? throw new TransferException($"The server reported creating '{folder}', but it wasn't found", TransferErrorKind.Protocol, side: TransferSide.Target);
    }

    /// <inheritdoc />
    /// <remarks>
    /// WebDAV deletes a folder with everything in it, so what comes into it between asking whether it's empty and deleting
    /// it goes too.
    /// </remarks>
    public async Task<bool> DeleteEmptyFolderAsync(string path, CancellationToken cancellationToken)
    {
        var folder = SafePath(path);
        if (folder.Length == 0 || await GetAsync(folder, cancellationToken).ConfigureAwait(false) is { IsFolder: false })
        {
            return false;
        }
        var (status, body, _) = await PropFindAsync(UriOf(folder, folder: true), depth: 1, TransferSide.Target, cancellationToken).ConfigureAwait(false);
        if (status == HttpStatusCode.NotFound)
        {
            return true;
        }
        // Empty only when the server answers with the folder and nothing else, not even what a listing leaves out as it has
        // no path here
        if (Parse(body, out var answered) is not [{ IsFolder: true } found] || answered != 1 || found.Path != folder)
        {
            return false;
        }
        await DeleteAsync(found, cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <inheritdoc />
    public async Task<StorageItem> MoveAsync(StorageItem item, string path, CancellationToken cancellationToken) =>
        await MoveAsync(this, item, path, cancellationToken).ConfigureAwait(false) ??
            throw new TransferException($"The server can't move '{item.Path}' to '{path}'", TransferErrorKind.Unsupported, side: TransferSide.Target);

    /// <inheritdoc />
    public async Task<StorageItem?> TryMoveFromAsync(IStorage from, StorageItem item, string path, CancellationToken cancellationToken) =>
        from is WebDavStorage other && SharesServerWith(other) && await SignsInAsAsync(other, cancellationToken).ConfigureAwait(false)
            ? await MoveAsync(other, item, path, cancellationToken).ConfigureAwait(false)
            : null;

    // null where the server says it can't do that between these folders
    private async Task<StorageItem?> MoveAsync(WebDavStorage from, StorageItem item, string path, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(item);
        var to = SafePath(path);
        if (item.Path.Length == 0 || to.Length == 0)
        {
            throw new TransferException("The storage's own folder can't be moved", TransferErrorKind.Unsupported, side: TransferSide.Target);
        }
        await MakeFoldersAsync(Parent(to), cancellationToken).ConfigureAwait(false);
        // Never over what's there, as a folder storage doesn't either
        using var held = await PathLock.AcquireAsync(Root.AbsoluteUri, to, cancellationToken).ConfigureAwait(false);
        using (var response = await ChangeAsync(() => To(Move, from.UriOf(item.Path, item.IsFolder), UriOf(to, item.IsFolder), replace: false), cancellationToken).ConfigureAwait(false))
        {
            // To another server or disk (RFC 4918, section 9.9.4), or for want of the method
            if ((int)response.StatusCode is 502 or 405 or 501 && await from.GetAsync(item.Path, cancellationToken).ConfigureAwait(false) != null)
            {
                return null;
            }
            if (!await HasMovedAsync(response, item, to, replace: false, cancellationToken).ConfigureAwait(false))
            {
                throw AlreadyExists(to);
            }
        }
        return await GetAsync(to, cancellationToken).ConfigureAwait(false)
            ?? throw new TransferException($"The server reported moving '{item.Path}' to '{to}', but it wasn't found", TransferErrorKind.Protocol, side: TransferSide.Target);
    }

    // Moves on the server; false when something is there that isn't to be replaced
    private async Task<bool> SendToAsync(StorageItem item, string to, bool replace, CancellationToken cancellationToken)
    {
        using var response = await ChangeAsync(() => To(Move, UriOf(item.Path, item.IsFolder), UriOf(to, item.IsFolder), replace), cancellationToken).ConfigureAwait(false);
        return await HasMovedAsync(response, item, to, replace, cancellationToken).ConfigureAwait(false);
    }

    private async Task<bool> HasMovedAsync(HttpResponseMessage response, StorageItem item, string to, bool replace, CancellationToken cancellationToken)
    {
        // Not 207, which says what of a folder couldn't be moved
        if (response.IsSuccessStatusCode && (int)response.StatusCode != 207)
        {
            return true;
        }
        // A folder that's where a file is to go is refused in other ways too, such as by Apache, which redirects to it
        if (!replace && (response.StatusCode == HttpStatusCode.PreconditionFailed ||
            !item.IsFolder && await GetAsync(to, cancellationToken).ConfigureAwait(false) is { IsFolder: true }))
        {
            return false;
        }
        throw Failure(response, TransferSide.Target);
    }

    private static HttpRequestMessage To(HttpMethod method, Uri from, Uri to, bool replace)
    {
        var request = new HttpRequestMessage(method, from);
        request.Headers.Add("Destination", to.AbsoluteUri);
        request.Headers.Add("Overwrite", replace ? "T" : "F");
        return request;
    }

    // Whether the server of another storage is this one's, so it may copy between them
    private bool SharesServerWith(WebDavStorage other) =>
        Uri.Compare(Root, other.Root, UriComponents.SchemeAndServer, UriFormat.SafeUnescaped, StringComparison.OrdinalIgnoreCase) == 0;

    // Whether both sign in as the same user. For another, the same address can lead to other files, as it does on Nextcloud
    private async Task<bool> SignsInAsAsync(WebDavStorage other, CancellationToken cancellationToken)
    {
        if (Transport == other.Transport)
        {
            return true;
        }
        if (Transport.Client != other.Transport.Client)
        {
            return false;
        }
        async Task<string> HeadersAsync(HttpTransport transport)
        {
            using var request = new HttpRequestMessage(Copy, Root);
            await (transport.ConfigureRequest?.Invoke(request, cancellationToken) ?? Task.CompletedTask).ConfigureAwait(false);
            return request.Headers.ToString();
        }
        return await HeadersAsync(Transport).ConfigureAwait(false) == await HeadersAsync(other.Transport).ConfigureAwait(false);
    }

    // How often the server is asked how far a copy is, less and less often, and how long it may say nothing
    private static readonly TimeSpan s_firstLook = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan s_mostBetweenLooks = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan s_longestSilence = TimeSpan.FromMinutes(1);

    /// <summary>
    /// Has the server copy a file of <paramref name="from"/>, on the same server, to <paramref name="to"/> here, where nothing is.
    /// </summary>
    /// <returns><c>false</c> when it doesn't</returns>
    private async Task<bool> TryCopyAsync(WebDavStorage from, string path, string to, IProgress<long> copied, CancellationToken cancellationToken)
    {
        if (!await SignsInAsAsync(from, cancellationToken).ConfigureAwait(false))
        {
            return false;
        }
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var copying = ChangeAsync(() => To(Copy, from.UriOf(path), UriOf(to), replace: false), stop.Token);
        try
        {
            await WatchAsync(copying, to, copied, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception)
        {
            stop.Cancel();
            _ = DropAsync(copying);
            throw;
        }
        using var response = await copying.ConfigureAwait(false);
        return (int)response.StatusCode switch
        {
            201 or 204 => true,
            // What's in between gave up on it, but the server may go on
            408 or 502 or 503 or 504 => throw Failure(response, TransferSide.Target),
            // Also 207, which says what couldn't be copied
            _ => false
        };
    }

    // An answer nobody waits for anymore
    private static async Task DropAsync(Task<HttpResponseMessage> answer)
    {
        try
        {
            (await answer.ConfigureAwait(false)).Dispose();
        }
        catch (Exception ex) when (ex is OperationCanceledException or TransferException)
        {
            // It never came
        }
    }

    // Waits for a copy, which the server only answers once it's done, and asks meanwhile how much of the file is there. That
    // also says whether the server is
    private async Task WatchAsync(Task copying, string to, IProgress<long> copied, CancellationToken cancellationToken)
    {
        var silent = Stopwatch.StartNew();
        for (var wait = s_firstLook; await Task.WhenAny(copying, Task.Delay(wait, cancellationToken)).ConfigureAwait(false) != copying;)
        {
            cancellationToken.ThrowIfCancellationRequested();
            wait = TimeSpan.FromTicks(Math.Min(wait.Ticks * 2, s_mostBetweenLooks.Ticks));
            using var limited = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            limited.CancelAfter(s_longestSilence - silent.Elapsed is { Ticks: > 0 } left ? left : TimeSpan.Zero);
            try
            {
                if (await GetAsync(to, limited.Token).ConfigureAwait(false) is { Size: long there })
                {
                    copied.Report(there);
                }
                silent.Restart();
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested && ex is TransferException or OperationCanceledException)
            {
                if (silent.Elapsed >= s_longestSilence)
                {
                    throw new TransferException("The server stopped answering while it copied a file", TransferErrorKind.Timeout, isTransient: true, side: TransferSide.Target, innerException: ex);
                }
            }
        }
    }

    // Sends a request that changes something. What another has locked while it changes the same, such as rclone a folder two
    // make at once, is free again a moment later
    private async Task<HttpResponseMessage> ChangeAsync(Func<HttpRequestMessage> make, CancellationToken cancellationToken)
    {
        for (var tries = 1; ; tries++)
        {
            using var request = make();
            var response = await Transport.SendAsync(request, TransferSide.Target, cancellationToken).ConfigureAwait(false);
            if (response.StatusCode != Locked || tries == MostTriesLocked)
            {
                return response;
            }
            response.Dispose();
            await Task.Delay(TimeSpan.FromMilliseconds(25 * tries), cancellationToken).ConfigureAwait(false);
        }
    }

    private static TransferException AlreadyExists(string path) =>
        new($"There's something at '{path}' already", TransferErrorKind.AlreadyExists, side: TransferSide.Target);

    // The folders on the way to a file, made from the first missing one; a folder that's there is answered 405
    internal async Task MakeFoldersAsync(string folder, CancellationToken cancellationToken)
    {
        if (folder.Length == 0 || await GetAsync(folder, cancellationToken).ConfigureAwait(false) is { IsFolder: true })
        {
            return;
        }
        var path = "";
        foreach (var segment in RelativePath.Split(folder))
        {
            path = RelativePath.Combine(path, segment);
            var folderUri = UriOf(path, folder: true);
            using var response = await ChangeAsync(() => new HttpRequestMessage(MakeCollection, folderUri), cancellationToken).ConfigureAwait(false);
            // One that another makes in the same moment is refused in other ways, such as 403 by Apache
            if (!response.IsSuccessStatusCode && response.StatusCode != HttpStatusCode.MethodNotAllowed &&
                await GetAsync(path, cancellationToken).ConfigureAwait(false) is not { IsFolder: true })
            {
                throw Failure(response, TransferSide.Target);
            }
        }
    }

    internal static string Parent(string path)
    {
        var slash = path.LastIndexOf('/');
        return slash < 0 ? "" : path.Substring(0, slash);
    }

    // Checked as a relative path; a name the server can't keep is its to refuse
    private static string SafePath(string path) => string.Join("/", RelativePath.Split(path));

    // An unsuccessful answer as an error; one that refuses the credentials says so, as that's what it is for a storage, and
    // one that says it's locked goes away, such as once whoever has a document open closes it
    private static HttpTransferException Failure(HttpResponseMessage response, TransferSide side) => response.StatusCode switch
    {
        HttpStatusCode.Unauthorized => HttpTransferException.FromResponse(response, "The server refused the user name or password", TransferErrorKind.Unauthorized, isTransient: false, side),
        Locked => HttpTransferException.FromResponse(response, "The server has it locked", TransferErrorKind.AccessDenied, isTransient: true, side),
        _ => HttpTransferException.FromResponse(response, side)
    };

    private static bool EndsWithSlash(string text) => text.Length > 0 && text[text.Length - 1] == '/';

    // The item at a path and, at depth 1, what's in it; null when there's nothing there
    private async Task<List<StorageItem>?> FindAsync(string path, int depth, TransferSide side, CancellationToken cancellationToken)
    {
        // A folder's children are asked with its /; otherwise the path is asked as it is, and again with a / when the
        // server redirects there, as it does for a folder
        var asked = UriOf(path, folder: depth > 0 && path.Length > 0);
        var (status, body, redirected) = await PropFindAsync(asked, depth, side, cancellationToken).ConfigureAwait(false);
        if (redirected && path.Length > 0 && !EndsWithSlash(asked.AbsolutePath))
        {
            (status, body, _) = await PropFindAsync(UriOf(path, folder: true), depth, side, cancellationToken).ConfigureAwait(false);
        }
        return status == HttpStatusCode.NotFound ? null : Parse(body, out _);
    }

    private async Task<(HttpStatusCode Status, string Body, bool Redirected)> PropFindAsync(Uri uri, int depth, TransferSide side, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(PropFind, uri) { Content = new StringContent(Properties, Encoding.UTF8, "application/xml") };
        request.Headers.Add("Depth", depth.ToString(CultureInfo.InvariantCulture));
        using var response = await Transport.SendAsync(request, side, cancellationToken).ConfigureAwait(false);
        var redirected = response.RequestMessage?.RequestUri is { } final && final != uri;
        if (response.StatusCode == HttpStatusCode.NotFound && !redirected)
        {
            return (response.StatusCode, "", false);
        }
        if (redirected && !response.IsSuccessStatusCode)
        {
            return (response.StatusCode, "", true);
        }
        if ((int)response.StatusCode != 207)
        {
            throw response.IsSuccessStatusCode
                ? HttpTransferException.FromResponse(response, $"The server responded with {(int)response.StatusCode} instead of a folder listing. Check that {Root} is a WebDAV folder", TransferErrorKind.Protocol, isTransient: false, side)
                : Failure(response, side);
        }
#if NET8_0_OR_GREATER
        var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
#else
        var body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
#endif
        return (response.StatusCode, body, redirected);
    }

    // Each response of a multistatus as an item, with the properties the server found for it, and how many it answered with,
    // as one outside the storage is left out
    private List<StorageItem> Parse(string body, out int answered)
    {
        XDocument document;
        try
        {
            document = XDocument.Parse(body);
        }
        catch (XmlException ex)
        {
            throw new TransferException($"The server's listing isn't XML: {ex.Message}", TransferErrorKind.Protocol, side: TransferSide.Source, innerException: ex);
        }
        var items = new List<StorageItem>();
        answered = 0;
        foreach (var response in document.Descendants(Dav + "response"))
        {
            answered++;
            if (response.Element(Dav + "href")?.Value is not { Length: > 0 } href || PathOf(href) is not { } path)
            {
                continue;
            }
            var properties = response.Elements(Dav + "propstat")
                .Where(propstat => propstat.Element(Dav + "status")?.Value.Contains(" 200 ") != false)
                .SelectMany(propstat => propstat.Elements(Dav + "prop").Elements())
                .ToList();
            var isFolder = properties.Any(property => property.Name == Dav + "resourcetype" && property.Element(Dav + "collection") != null)
                || EndsWithSlash(href);
            string? Value(string name) => properties.FirstOrDefault(property => property.Name == Dav + name)?.Value is { Length: > 0 } value ? value : null;
            items.Add(new StorageItem(path, path.Length == 0 ? "" : path.Substring(path.LastIndexOf('/') + 1), isFolder)
            {
                Size = !isFolder && long.TryParse(Value("getcontentlength"), NumberStyles.None, CultureInfo.InvariantCulture, out var size) ? size : null,
                Modified = DateTimeOffset.TryParse(Value("getlastmodified"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var modified) ? modified : null,
                Version = isFolder ? null : Value("getetag")
            });
        }
        return items;
    }

    // A response's href, a path or a whole URL, as a path in the storage; null for one outside it
    private string? PathOf(string href)
    {
        if (!Uri.TryCreate(Root, href, out var uri))
        {
            return null;
        }
        var full = Uri.UnescapeDataString(uri.AbsolutePath).TrimEnd('/');
        var root = Uri.UnescapeDataString(Root.AbsolutePath).TrimEnd('/');
        if (full.Length == root.Length)
        {
            return string.Equals(full, root, StringComparison.OrdinalIgnoreCase) ? "" : null;
        }
        if (full.Length < root.Length + 1 || full[root.Length] != '/' || !full.StartsWith(root, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }
        var path = full.Substring(root.Length + 1);
        return RelativePath.IsValid(path) ? path : null;
    }

    /// <summary>
    /// Reads a file with <c>GET</c>, and says whose it is, so its server can copy it.
    /// </summary>
    private sealed class WebDavSource(WebDavStorage storage, string path, HttpSource get) : ITransferSource
    {
        public WebDavStorage Storage => storage;

        public string Path => path;

        public Task<SourceInfo> GetInfoAsync(CancellationToken cancellationToken) => get.GetInfoAsync(cancellationToken);

        public Task<SourceRead> OpenReadAsync(ReadRequest request, CancellationToken cancellationToken) => get.OpenReadAsync(request, cancellationToken);
    }

    /// <summary>
    /// Writes a file with <c>PUT</c>, once the folders on its way are there, into a partial file, which a <c>MOVE</c> then
    /// gives the file's name.
    /// </summary>
    private sealed class WebDavTarget(WebDavStorage storage, string path, WriteMode mode) : ICopyingTarget
    {
        public bool CanCopy(ITransferSource source) => source is WebDavSource from && storage.SharesServerWith(from.Storage);

        public TargetCapabilities Capabilities { get; } = storage.Transport.Put(storage.UriOf(path)).Capabilities with { Verifiable = true };

        public async Task<ITargetSession> OpenAsync(TargetOpenRequest request, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(request);
            await storage.MakeFoldersAsync(Parent(path), cancellationToken).ConfigureAwait(false);
            // A MOVE that replaces a folder deletes everything in it
            if (mode != WriteMode.KeepBoth && await storage.GetAsync(path, cancellationToken).ConfigureAwait(false) is { } there && (there.IsFolder || mode == WriteMode.Fail))
            {
                throw AlreadyExists(path);
            }
            // HTTP has no way to make a file only if there's none that every server knows, but no other transfer has this name
            var partial = new PartialFile(storage.Root.AbsoluteUri, StorageFileNames.CreatePartial(path), path, mode);
            var put = storage.Transport.Put(storage.UriOf(partial.PartialPath));
            return new WebDavSession(storage, partial, await put.OpenAsync(request, cancellationToken).ConfigureAwait(false), request.Source.Length);
        }
    }

    /// <summary>
    /// A <c>PUT</c>'s session, whose file takes its name at the end.
    /// </summary>
    private sealed class WebDavSession(WebDavStorage storage, PartialFile file, ITargetSession put, long? length) : ITargetSession, IVerifiableSession, ICopyingSession
    {
        public string? ResumeToken => put.ResumeToken;

        public string? Location => storage.UriOf(file.Path).AbsoluteUri;

        public IReadOnlyDictionary<string, string> Metadata => new Dictionary<string, string>
        {
            [StorageMetadata.Path] = file.Path,
            [StorageMetadata.PartialPath] = file.PartialPath
        };

        public Task WritePartAsync(ByteRange range, Stream content, CancellationToken cancellationToken) => put.WritePartAsync(range, content, cancellationToken);

        public async Task<bool> CopyAsync(ITransferSource source, ByteRange range, IProgress<long> copied, CancellationToken cancellationToken) =>
            source is WebDavSource from && range.Start == 0 && await storage.TryCopyAsync(from.Storage, from.Path, file.PartialPath, copied, cancellationToken).ConfigureAwait(false);

        public async Task<Stream> OpenReadAsync(ByteRange range, CancellationToken cancellationToken)
        {
            var written = storage.Transport.Get(storage.UriOf(file.PartialPath));
            if (range.Start > 0)
            {
                return (await written.OpenReadAsync(new ReadRequest(range), cancellationToken).ConfigureAwait(false)).Content;
            }
            // Not every server can read a range, and nearly always it's all of the file
            return (await written.OpenReadAsync(new ReadRequest(ByteRange.All), cancellationToken).ConfigureAwait(false)).Content;
        }

        public async Task CompleteAsync(CancellationToken cancellationToken)
        {
            await put.CompleteAsync(cancellationToken).ConfigureAwait(false);
            // Not every server says how long a file is
            if (length is long whole && await storage.GetAsync(file.PartialPath, cancellationToken).ConfigureAwait(false) is { Size: long written } && file.CheckLength(written, whole))
            {
                throw new TransferException($"The server has {written} bytes of a file of {whole}", TransferErrorKind.Integrity, side: TransferSide.Target);
            }
            await file.TakeNameAsync(async (path, replace) =>
            {
                if (replace && await storage.GetAsync(path, cancellationToken).ConfigureAwait(false) is { IsFolder: true })
                {
                    throw AlreadyExists(path);
                }
                return await storage.SendToAsync(new StorageItem(file.PartialPath, file.PartialPath, IsFolder: false), path, replace, cancellationToken).ConfigureAwait(false);
            }, async path => await storage.GetAsync(path, cancellationToken).ConfigureAwait(false) != null, cancellationToken).ConfigureAwait(false);
        }

        public async Task AbortAsync(CancellationToken cancellationToken)
        {
            await put.AbortAsync(cancellationToken).ConfigureAwait(false);
            await storage.DeleteAsync(new StorageItem(file.PartialPath, file.PartialPath, IsFolder: false), cancellationToken).ConfigureAwait(false);
        }

        public ValueTask DisposeAsync() => put.DisposeAsync();
    }
}
