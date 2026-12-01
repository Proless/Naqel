using Naqel.Application;
using Naqel.Contracts;

namespace Naqel.Server;

/// <summary>
/// Runs Naqel for as long as the server runs: it starts before the server takes requests, and stops, letting its jobs
/// pause where they are, when the server stops.
/// </summary>
internal sealed class NaqelHost(NaqelAppOptions options, ILogger<NaqelHost> logger) : IHostedService, IAsyncDisposable
{
    private NaqelApp? _app;

    public INaqel Naqel => _app ?? throw new InvalidOperationException("Naqel hasn't started yet.");

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        _app = await NaqelApp.StartAsync(options, cancellationToken).ConfigureAwait(false);
        Log.Started(logger, options.DataDirectory);
    }

    public async Task StopAsync(CancellationToken cancellationToken) => await DisposeAsync().ConfigureAwait(false);

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _app, null) is { } app)
        {
            await app.DisposeAsync().ConfigureAwait(false);
        }
    }
}

internal static partial class Log
{
    [LoggerMessage(LogLevel.Information, "Naqel runs on its data in {DataDirectory}")]
    public static partial void Started(ILogger logger, string dataDirectory);
}
