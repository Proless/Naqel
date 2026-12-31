using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using Naqel.Contracts;
using Naqel.Http;
using Naqel.Storage;

namespace Naqel.Client;

/// <summary>
/// A Naqel Server, through its REST API and its events over SignalR, as <see cref="INaqel"/>: a UI that uses the
/// contracts manages a server with it the same way as Naqel in-process.
/// </summary>
/// <remarks>
/// <para>
/// An operation fails with the <see cref="NaqelException"/> the server threw, with the same
/// <see cref="NaqelErrorCode"/>; one the server can't be reached for, or that it answers with something other than
/// Naqel's problem details, fails with <see cref="NaqelErrorCode.Failed"/>.
/// </para>
/// <para>
/// Requests have no timeout of their own, as some last until the user answers, such as signing in; their cancellation
/// tokens stop them.
/// </para>
/// </remarks>
public sealed class NaqelClient : INaqel, IAsyncDisposable
{
    // Events the reader hasn't taken yet; a reader that falls further behind is told so, as in-process
    private const int MaxWaitingEvents = 10_000;

    private readonly HttpClient _http;
    // The same client, for the files' sources
    private readonly HttpTransport _files;
    private readonly HubConnection _hub;
    private readonly SemaphoreSlim _connecting = new(1, 1);
    private readonly CancellationTokenSource _disposed = new();
    private readonly Lock _lock = new();
    private readonly List<Task> _subscribing = [];

    /// <summary>
    /// A client for the server at <paramref name="server"/>, such as <c>http://nas:5080/</c>. Nothing is sent until
    /// the first operation or subscription.
    /// </summary>
    /// <param name="server">The server's address, with the path it's served under behind a proxy, if any</param>
    /// <param name="options">How to reach it, or <c>null</c> for the defaults</param>
    public NaqelClient(Uri server, NaqelClientOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(server);
        if (!server.IsAbsoluteUri)
        {
            throw new ArgumentException("The server's address must be absolute, such as http://nas:5080/", nameof(server));
        }
        options ??= new NaqelClientOptions();
        Server = server.AbsoluteUri.EndsWith('/') ? server : new Uri(server.AbsoluteUri + "/");
        var api = new Uri(Server, "api/v1/");

#pragma warning disable CA2000 // The HttpClient disposes the handler
        HttpMessageHandler handler = options.CreateHandler is { } createHandler ? createHandler() : new HttpClientHandler { UseCookies = false };
        if (options.KeepCookies)
        {
            handler = new CookieHandler(handler);
        }
        _http = new HttpClient(handler, disposeHandler: true);
#pragma warning restore CA2000
        _http.BaseAddress = api;
        _http.Timeout = Timeout.InfiniteTimeSpan;
        if (options.ApiKey is { } apiKey)
        {
            _http.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", apiKey);
        }

        _files = new HttpTransport(_http);

        _hub = new HubConnectionBuilder()
            .WithUrl(new Uri(api, "events"), connection =>
            {
                if (options.ApiKey is { } key)
                {
                    connection.AccessTokenProvider = () => Task.FromResult<string?>(key);
                }
                if (options.CreateHandler is { } create)
                {
                    connection.HttpMessageHandlerFactory = _ => create();
                    connection.Transports = HttpTransportType.ServerSentEvents | HttpTransportType.LongPolling;
                }
            })
            .AddJsonProtocol(json =>
            {
                foreach (var converter in NaqelJson.Options.Converters)
                {
                    json.PayloadSerializerOptions.Converters.Add(converter);
                }
            })
            .Build();

        var serverApi = new ServerApi(_http, WaitForSubscriptionsAsync);
        _info = serverApi;
        Transfers = new TransferOperations(serverApi);
        Locations = new LocationOperations(serverApi);
        Prompts = new PromptOperations(serverApi);
        Accounts = new AccountOperations(serverApi);
        Plugins = new PluginOperations(serverApi);
        Engines = new EngineOperations(serverApi);
        Resolvers = new ResolverOperations(serverApi);
        DeviceFiles = new DeviceFileOperations(serverApi);
        Settings = new SettingsOperations(serverApi);
    }

    private readonly ServerApi _info;

    /// <summary>The server's address.</summary>
    public Uri Server { get; }

    /// <inheritdoc/>
    public ITransferOperations Transfers { get; }

    /// <inheritdoc/>
    public ILocationOperations Locations { get; }

    /// <inheritdoc/>
    public IPromptOperations Prompts { get; }

    /// <inheritdoc/>
    public IAccountOperations Accounts { get; }

    /// <inheritdoc/>
    public IPluginOperations Plugins { get; }

    /// <inheritdoc/>
    public IEngineOperations Engines { get; }

    /// <inheritdoc/>
    public IResolverOperations Resolvers { get; }

    /// <inheritdoc />
    public IDeviceFileOperations DeviceFiles { get; }

    /// <inheritdoc/>
    public ISettingsOperations Settings { get; }

    /// <inheritdoc/>
    /// <remarks>It's outside the API's version, so it answers whichever versions the server supports.</remarks>
    public Task<NaqelInfo> GetInfoAsync(CancellationToken cancellationToken = default) =>
        _info.GetAsync<NaqelInfo>("../info", cancellationToken);

    /// <summary>
    /// One of the server's locations as a storage, whose files and folders are read from there, such as by a transfer to
    /// this computer: several parts of a file at once, and on from where a transfer broke off, as long as the file is the
    /// same. Nothing can be written to it. It's of no use once the client is disposed of.
    /// </summary>
    /// <param name="location">The location's name</param>
    public IStorage GetStorage(string location)
    {
        ArgumentException.ThrowIfNullOrEmpty(location);
        return new LocationStorage(location, Locations, _files);
    }

    /// <summary>
    /// Whether the server has a password, and whether this client may use it: it has none, or the client's API key is
    /// one of its.
    /// </summary>
    public Task<ServerAccessInfo> GetAccessAsync(CancellationToken cancellationToken = default) =>
        _info.GetAsync<ServerAccessInfo>("auth", cancellationToken);

    /// <summary>
    /// A link that signs a browser in to the server once, within a minute, and goes on to its web UI: for an app with an
    /// API key to open its window with, so the key never reaches the page. On a server without a password,
    /// it goes straight on.
    /// </summary>
    /// <exception cref="NaqelException">The client has no valid API key for a server with a password
    /// (<see cref="NaqelErrorCode.Unauthorized"/>)</exception>
    public async Task<Uri> CreateSignInLinkAsync(CancellationToken cancellationToken = default)
    {
        var link = await _info.SendAsync<SignInLinkInfo>(HttpMethod.Post, "auth/sign-in-links", null, cancellationToken).ConfigureAwait(false);
        return new Uri(Server, link.Url);
    }

    /// <summary>
    /// Removes one of the server's API keys, such as the client's own when the app forgets the server.
    /// </summary>
    public Task RemoveApiKeyAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(id);
        return _info.SendAsync(HttpMethod.Delete, $"auth/keys/{ServerApi.Segment(id)}", cancellationToken);
    }

    /// <summary>
    /// Makes an API key on a server with a password: signs in with it, makes the key, and signs out again. The key is
    /// in the answer only; keep it, and the password is needed no more.
    /// </summary>
    /// <param name="server">The server's address</param>
    /// <param name="password">The server's password</param>
    /// <param name="name">What the key is for, such as the app and the computer that use it</param>
    /// <param name="options">How to reach it; its <see cref="NaqelClientOptions.ApiKey"/> isn't used</param>
    /// <param name="cancellationToken">Stops it</param>
    /// <exception cref="NaqelException">The password isn't the server's (<see cref="NaqelErrorCode.Unauthorized"/>),
    /// too many tries were made (<see cref="NaqelErrorCode.Failed"/>), or the server can't be reached</exception>
    public static async Task<NewApiKeyInfo> CreateApiKeyAsync(Uri server, string password, string name, NaqelClientOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(password);
        ArgumentException.ThrowIfNullOrEmpty(name);
        // A client of its own, with the sign-in's cookie, which only these few requests carry
        await using var client = new NaqelClient(server, new NaqelClientOptions { CreateHandler = options?.CreateHandler, KeepCookies = true });
        await client._info.SendAsync(HttpMethod.Post, "auth/sign-in", cancellationToken, new { password }).ConfigureAwait(false);
        try
        {
            return await client._info.SendAsync<NewApiKeyInfo>(HttpMethod.Post, "auth/keys", new { name }, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            await client._info.SendAsync(HttpMethod.Post, "auth/sign-out", CancellationToken.None).ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    /// <remarks>
    /// The subscription starts as this is called: the client's operations wait until the server has it in place, so
    /// it hears what they change. Losing the connection ends the events with <see cref="NaqelErrorCode.Failed"/>.
    /// </remarks>
    public IAsyncEnumerable<NaqelEvent> SubscribeAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed.IsCancellationRequested, this);
        var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _disposed.Token);
        var subscribing = SubscribeCoreAsync(stop.Token);
        lock (_lock)
        {
            _subscribing.RemoveAll(task => task.IsCompleted);
            _subscribing.Add(subscribing);
        }
        return ReadAsync(subscribing, stop, cancellationToken);
    }

    private async Task<ChannelReader<NaqelEvent?>> SubscribeCoreAsync(CancellationToken cancellationToken)
    {
        try
        {
            await ConnectAsync(cancellationToken).ConfigureAwait(false);
            var reader = await _hub.StreamAsChannelAsync<NaqelEvent?>("Subscribe", cancellationToken).ConfigureAwait(false);
            // The stream starts with null once the server has the subscription in place
            if (!await reader.WaitToReadAsync(cancellationToken).ConfigureAwait(false) || !reader.TryRead(out var first) || first != null)
            {
                throw new NaqelException(NaqelErrorCode.Failed, "The server's events didn't start as Naqel's do");
            }
            return reader;
        }
        catch (Exception ex) when (ToNaqelException(ex, cancellationToken) is { } mapped)
        {
            throw mapped;
        }
    }

    private async IAsyncEnumerable<NaqelEvent> ReadAsync(Task<ChannelReader<NaqelEvent?>> subscribing, CancellationTokenSource stop,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        using var _ = stop;
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, stop.Token);
        try
        {
            var reader = await subscribing.ConfigureAwait(false);
            while (true)
            {
                NaqelEvent? item;
                try
                {
                    if (!await reader.WaitToReadAsync(linked.Token).ConfigureAwait(false))
                    {
                        yield break;
                    }
                    if (reader.CanCount && reader.Count > MaxWaitingEvents)
                    {
                        throw new NaqelException(NaqelErrorCode.FellBehind, "Connection out of sync. Reload the page.");
                    }
                    if (!reader.TryRead(out item) || item == null)
                    {
                        continue;
                    }
                }
                catch (Exception ex) when (ToNaqelException(ex, linked.Token) is { } mapped)
                {
                    throw mapped;
                }
                yield return item;
            }
        }
        finally
        {
            // Ends the server's stream too, also when the reader stops early
            await stop.CancelAsync().ConfigureAwait(false);
        }
    }

    // What ends the events: the server's own error by its code, a lost connection as failed; cancelling stays cancelling
    private NaqelException? ToNaqelException(Exception exception, CancellationToken cancellationToken) => exception switch
    {
        NaqelException => null,
        OperationCanceledException when cancellationToken.IsCancellationRequested => null,
        ObjectDisposedException when _disposed.IsCancellationRequested => null,
        HubException hub => FromHub(hub),
        _ => new NaqelException(NaqelErrorCode.Failed, $"Lost the connection to the Naqel Server's events at {Server}: {exception.Message}", exception)
    };

    // The server's hub passes on a NaqelException as a message that starts with its code, such as "FellBehind: ..."
    private static NaqelException FromHub(HubException exception)
    {
        foreach (var code in Enum.GetValues<NaqelErrorCode>())
        {
            var prefix = code + ": ";
            var at = exception.Message.IndexOf(prefix, StringComparison.Ordinal);
            if (at >= 0)
            {
                return new NaqelException(code, exception.Message[(at + prefix.Length)..], exception);
            }
        }
        return new NaqelException(NaqelErrorCode.Failed, exception.Message, exception);
    }

    private async Task ConnectAsync(CancellationToken cancellationToken)
    {
        await _connecting.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_hub.State == HubConnectionState.Disconnected)
            {
                await _hub.StartAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.Unauthorized)
        {
            throw new NaqelException(NaqelErrorCode.Unauthorized, $"The Naqel Server at {Server} has a password, and needs one of its API keys", ex);
        }
        catch (HttpRequestException ex)
        {
            throw new NaqelException(NaqelErrorCode.Failed, $"Can't reach the Naqel Server's events at {Server}: {ex.Message}", ex);
        }
        finally
        {
            _connecting.Release();
        }
    }

    // Operations wait for the subscriptions started before them, so those hear what the operations change
    private async Task WaitForSubscriptionsAsync()
    {
        Task[] pending;
        lock (_lock)
        {
            _subscribing.RemoveAll(task => task.IsCompleted);
            pending = [.. _subscribing];
        }
        if (pending.Length > 0)
        {
            // A subscription that fails tells its reader why; the operation goes on
            await Task.WhenAll(pending).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    /// <summary>
    /// Ends the subscriptions and the connection.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        if (_disposed.IsCancellationRequested)
        {
            return;
        }
        await _disposed.CancelAsync().ConfigureAwait(false);
        await _hub.DisposeAsync().ConfigureAwait(false);
        _files.Dispose();
        _http.Dispose();
        _connecting.Dispose();
        _disposed.Dispose();
    }
}
