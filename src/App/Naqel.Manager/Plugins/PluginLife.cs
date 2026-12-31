using Naqel.Plugins;

namespace Naqel.Manager;

/// <summary>
/// A plugin itself, between loading and unloading: starts and stops the work it does by itself, and disposes it. Whatever of
/// it fails or hangs is reported and left behind.
/// </summary>
internal sealed class PluginLife(INaqelPlugin? instance, IReadOnlyList<Func<CancellationToken, Task>> work)
{
    private readonly Lock _lock = new();
    private (CancellationTokenSource Stopping, Task Running)? _running;
    private bool _released;

    /// <summary>Starts its work, unless it runs already or the plugin is gone.</summary>
    public void Start()
    {
        lock (_lock)
        {
            if (_released || _running != null || work.Count == 0)
            {
                return;
            }
            var stopping = new CancellationTokenSource();
            _running = (stopping, Task.WhenAll(work.Select(run => Task.Run(() => RunAsync(run, stopping.Token), CancellationToken.None))));
        }
    }

    /// <summary>Has its work end, and waits for it no longer than <see cref="TransferManager.UnloadsWithin"/>.</summary>
    public async Task StopAsync(TimeProvider time)
    {
        (CancellationTokenSource Stopping, Task Running) running;
        lock (_lock)
        {
            if (_running is not { } now)
            {
                return;
            }
            running = now;
            _running = null;
        }
        // On a thread of its own, as what the plugin does on canceling may block
        await WithinAsync(work[0], "its background work", async () =>
        {
            await running.Stopping.CancelAsync().ConfigureAwait(false);
            await running.Running.ConfigureAwait(false);
            running.Stopping.Dispose();
        }, time).ConfigureAwait(false);
    }

    /// <summary>Stops its work and disposes it, once, if it's <see cref="IAsyncDisposable"/>.</summary>
    public async Task ReleaseAsync(TimeProvider time)
    {
        lock (_lock)
        {
            if (_released)
            {
                return;
            }
            _released = true;
        }
        await StopAsync(time).ConfigureAwait(false);
        if (instance is IAsyncDisposable disposable)
        {
            await WithinAsync(instance, nameof(IAsyncDisposable.DisposeAsync), () => disposable.DisposeAsync().AsTask(), time).ConfigureAwait(false);
        }
    }

    private static async Task RunAsync(Func<CancellationToken, Task> run, CancellationToken stopping)
    {
        try
        {
            await run(stopping).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested)
        {
            // As asked
        }
#pragma warning disable CA1031 // A plugin's work can fail in any way; the plugin is listed with why
        catch (Exception ex)
#pragma warning restore CA1031
        {
            PluginGuard.Report(run, "its background work", ex);
        }
    }

    private static async Task WithinAsync(object asked, string doing, Func<Task> end, TimeProvider time)
    {
        try
        {
            await Task.Run(end).WaitAsync(TransferManager.UnloadsWithin, time).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            PluginGuard.Report(asked, doing, new TimeoutException($"It still hadn't ended after {TransferManager.UnloadsWithin.TotalSeconds:0} seconds"));
        }
#pragma warning disable CA1031 // It's gone either way
        catch (Exception ex)
#pragma warning restore CA1031
        {
            PluginGuard.Report(asked, doing, ex);
        }
    }
}
