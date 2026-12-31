using Naqel.Application;
using Naqel.Contracts;

namespace Naqel.Server;

/// <summary>
/// Runs Naqel for as long as the server runs: it starts before the server takes requests, and stops, letting its transfers
/// pause where they are, when the server stops. Meanwhile, what the app warns of is in the server's log.
/// </summary>
internal sealed class NaqelHost(NaqelAppOptions options, ILogger<NaqelHost> logger, ILoggerFactory loggers) : IHostedService, IAsyncDisposable
{
    private readonly TraceToLog _warnings = new(loggers.CreateLogger("Naqel"));
    private readonly Lock _lock = new();
    private NaqelApp? _app;
    private Task? _stopped;

    public INaqel Naqel => _app ?? throw new InvalidOperationException("Naqel hasn't started yet.");

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        System.Diagnostics.Trace.Listeners.Add(_warnings);
        _app = await NaqelApp.StartAsync(options, cancellationToken).ConfigureAwait(false);
        Log.Started(logger, options.DataDirectory);
    }

    public async Task StopAsync(CancellationToken cancellationToken) => await DisposeAsync().ConfigureAwait(false);

    /// <summary>Stops Naqel, once: whoever asks again meanwhile, as a server that's told to stop twice does, waits for it too.</summary>
    public async ValueTask DisposeAsync()
    {
        Task stopped;
        lock (_lock)
        {
            stopped = _stopped ??= StopOnceAsync();
        }
        await stopped.ConfigureAwait(false);
    }

    private async Task StopOnceAsync()
    {
        if (Interlocked.Exchange(ref _app, null) is { } app)
        {
            await app.DisposeAsync().ConfigureAwait(false);
        }
        System.Diagnostics.Trace.Listeners.Remove(_warnings);
        _warnings.Dispose();
    }
}

internal static partial class Log
{
    [LoggerMessage(LogLevel.Information, "Naqel runs on its data in {DataDirectory}")]
    public static partial void Started(ILogger logger, string dataDirectory);
}
