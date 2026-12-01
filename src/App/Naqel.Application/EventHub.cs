using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Naqel.Contracts;

namespace Naqel.Application;

/// <summary>
/// Hands every event to every subscriber. Each subscriber has a queue of its own, so a slow one never holds up the
/// others; one that falls too far behind is dropped, and hears so.
/// </summary>
internal sealed class EventHub(int capacity)
{
    private readonly Lock _lock = new();
    private readonly List<Channel<NaqelEvent>> _subscribers = [];
    private bool _completed;

    public bool HasSubscribers
    {
        get
        {
            lock (_lock)
            {
                return _subscribers.Count > 0;
            }
        }
    }

    public void Publish(NaqelEvent naqelEvent)
    {
        lock (_lock)
        {
            for (var i = _subscribers.Count - 1; i >= 0; i--)
            {
                var channel = _subscribers[i];
                if (!channel.Writer.TryWrite(naqelEvent))
                {
                    channel.Writer.TryComplete(new NaqelException(NaqelErrorCode.FellBehind, "The events weren't read fast enough; list what's shown again and subscribe anew"));
                    _subscribers.RemoveAt(i);
                }
            }
        }
    }

    // Subscribes right away, not on the first read, so nothing that happens in between is missed
    public IAsyncEnumerable<NaqelEvent> Subscribe(CancellationToken cancellationToken)
    {
        var channel = Channel.CreateBounded<NaqelEvent>(new BoundedChannelOptions(capacity) { SingleReader = true, FullMode = BoundedChannelFullMode.Wait });
        lock (_lock)
        {
            if (_completed)
            {
                channel.Writer.TryComplete();
            }
            else
            {
                _subscribers.Add(channel);
            }
        }
        return ReadAsync(channel, cancellationToken);
    }

    // Ends every subscription, such as when Naqel stops
    public void Complete()
    {
        lock (_lock)
        {
            _completed = true;
            foreach (var channel in _subscribers)
            {
                channel.Writer.TryComplete();
            }
            _subscribers.Clear();
        }
    }

    private async IAsyncEnumerable<NaqelEvent> ReadAsync(Channel<NaqelEvent> channel, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        try
        {
            await foreach (var naqelEvent in channel.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            {
                yield return naqelEvent;
            }
        }
        finally
        {
            lock (_lock)
            {
                _subscribers.Remove(channel);
            }
        }
    }
}
