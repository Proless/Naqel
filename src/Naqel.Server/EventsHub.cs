using System.Runtime.CompilerServices;
using Microsoft.AspNetCore.SignalR;
using Naqel.Contracts;

namespace Naqel.Server;

/// <summary>
/// The contracts' events, as a SignalR stream: a client calls <c>Subscribe</c> and reads the events until it stops.
/// Reading too slowly ends the stream with an error whose message starts with <c>FellBehind:</c>.
/// </summary>
internal sealed class EventsHub(INaqel naqel) : Hub
{
    public async IAsyncEnumerable<NaqelEvent> Subscribe([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await using var events = naqel.SubscribeAsync(cancellationToken).GetAsyncEnumerator(cancellationToken);
        while (true)
        {
            // An exception while streaming doesn't pass the hub's filters, so the stream turns its own into HubException
            NaqelEvent item;
            try
            {
                if (!await events.MoveNextAsync().ConfigureAwait(false))
                {
                    yield break;
                }
                item = events.Current;
            }
            catch (NaqelException ex)
            {
                throw HubErrorFilter.ToHubException(ex);
            }
            yield return item;
        }
    }
}
