using System.Runtime.CompilerServices;
using Microsoft.AspNetCore.SignalR;
using Naqel.Contracts;

namespace Naqel.Server;

/// <summary>
/// The contracts' events, as a SignalR stream: a client calls <c>Subscribe</c> and reads the events until it stops.
/// The stream starts with <c>null</c> once the subscription is in place, so a client knows from when on it hears
/// every change. Reading too slowly ends the stream with an error whose message starts with <c>FellBehind:</c>.
/// </summary>
internal sealed class EventsHub(INaqel naqel) : Hub
{
    public async IAsyncEnumerable<NaqelEvent?> Subscribe([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        // Naqel subscribes as this is called, so every event from here on comes through
        await using var events = naqel.SubscribeAsync(cancellationToken).GetAsyncEnumerator(cancellationToken);
        yield return null;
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
