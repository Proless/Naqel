using System.Threading.Channels;
using Naqel.Plugins;

namespace Naqel.Manager;

/// <summary>
/// Hands one observer its events, in order and one at a time, apart from the jobs and the other observers.
/// </summary>
internal sealed class ObserverQueue
{
    private readonly Channel<JobEvent> _events = Channel.CreateUnbounded<JobEvent>(new UnboundedChannelOptions { SingleReader = true });
    private readonly IJobObserver _observer;
    private readonly Action<IJobObserver, JobEvent, Exception> _failed;
    private readonly CancellationTokenSource _givenUp;
    private readonly Task _loop;

    public ObserverQueue(IJobObserver observer, Action<IJobObserver, JobEvent, Exception> failed, CancellationToken shutdown)
    {
        _observer = observer;
        _failed = failed;
        _givenUp = CancellationTokenSource.CreateLinkedTokenSource(shutdown);
        _loop = Task.Run(() => RunAsync(shutdown, _givenUp.Token), CancellationToken.None);
    }

    public IJobObserver Observer => _observer;

    public void Post(JobEvent jobEvent) => _events.Writer.TryWrite(jobEvent);

    /// <summary>
    /// Lets the observer finish the events it already has, unless the manager's shutdown was canceled.
    /// </summary>
    public Task StopAsync()
    {
        _events.Writer.TryComplete();
        return _loop;
    }

    /// <summary>
    /// Lets the observer finish the events it already has, but only for so long: one that hangs is told to stop, and left behind.
    /// </summary>
    /// <returns>Whether it finished</returns>
    public async Task<bool> StopAsync(TimeSpan patience, TimeProvider time)
    {
        try
        {
            await StopAsync().WaitAsync(patience, time).ConfigureAwait(false);
            _givenUp.Dispose();
            return true;
        }
        catch (TimeoutException)
        {
            await _givenUp.CancelAsync().ConfigureAwait(false);
            return false;
        }
    }

    // Shutting down is told apart from being given up, as what hears of the first may do so before the other's token does
    private async Task RunAsync(CancellationToken shutdown, CancellationToken ended)
    {
        try
        {
            await foreach (var jobEvent in _events.Reader.ReadAllAsync(ended).ConfigureAwait(false))
            {
                try
                {
                    await _observer.OnEventAsync(jobEvent, ended).ConfigureAwait(false);
                }
                catch (Exception ex) when ((shutdown.IsCancellationRequested || ended.IsCancellationRequested) && ex is OperationCanceledException or ObjectDisposedException)
                {
                    // Shutting down: what it was doing ends with the manager, which an observer such as the hand-over
                    // may have been calling
                    return;
                }
                catch (Exception ex)
                {
                    // An observer's failure is its own; the next event still comes
                    _failed(_observer, jobEvent, ex);
                }
            }
        }
        catch (OperationCanceledException) when (ended.IsCancellationRequested)
        {
            // Shutting down
        }
    }
}
