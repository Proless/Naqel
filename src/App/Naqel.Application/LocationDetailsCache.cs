using System.Runtime.CompilerServices;
using Naqel.Contracts;
using Naqel.Storage;

namespace Naqel.Application;

/// <summary>
/// Where the locations really are and how much room they have, as their storages last said it. A storage may be on another machine, so it's asked
/// every few minutes at most, however often a UI asks.
/// </summary>
/// <param name="time">The clock</param>
internal sealed class LocationDetailsCache(TimeProvider time)
{
    /// <summary>How long a storage's answer is kept.</summary>
    internal static readonly TimeSpan KeptFor = TimeSpan.FromMinutes(5);

    /// <summary>How long a storage has to answer, as a share whose server is off may never do.</summary>
    internal static readonly TimeSpan AnswersWithin = TimeSpan.FromSeconds(10);

    // By the storage, which a location gets anew when it changes, and held weakly, as it may be a plugin's
    private readonly ConditionalWeakTable<IStorage, Known> _known = [];

    /// <summary>A storage's details: what it said last, or, where that's too long ago, what it says now.</summary>
    /// <exception cref="TimeoutException">The storage didn't answer in time</exception>
    /// <exception cref="Exception">The storage couldn't say; that isn't kept, so the next time asks it again</exception>
    public async Task<LocationDetails> OfAsync(IStorage storage, CancellationToken cancellationToken)
    {
        if (storage is not IStorageDetails measured)
        {
            return new LocationDetails();
        }
        var known = _known.GetValue(storage, _ => new Known());
        Task<LocationDetails> asking;
        lock (known)
        {
            if (known.Said is { } said && time.GetUtcNow() - known.At < KeptFor)
            {
                return said;
            }
            // One that's still asked isn't asked beside that, however often a UI asks, as each may hold a thread for good
            if (known.Asking is not { IsCompleted: false })
            {
                known.Asking = AskAsync(measured, known);
            }
            asking = known.Asking;
        }
        try
        {
            return await asking.WaitAsync(AnswersWithin, time, cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException ex)
        {
            throw new TimeoutException($"The storage didn't respond within {AnswersWithin.TotalSeconds:0} seconds", ex);
        }
    }

    // Not stopped with the one who asked first, as others may wait for it too
    private async Task<LocationDetails> AskAsync(IStorageDetails storage, Known known)
    {
        var details = await storage.GetDetailsAsync(CancellationToken.None).ConfigureAwait(false);
        var said = new LocationDetails
        {
            Path = details.Path,
            Backend = details.Backend,
            BackendType = details.BackendType,
            Available = details.Available,
            Total = details.Total
        };
        lock (known)
        {
            (known.Said, known.At) = (said, time.GetUtcNow());
        }
        return said;
    }

    /// <summary>Has a storage asked again the next time, as its room changed much, such as once its trash is emptied.</summary>
    public void Forget(IStorage storage) => _known.Remove(storage);

    private sealed class Known
    {
        public LocationDetails? Said { get; set; }

        public DateTimeOffset At { get; set; }

        public Task<LocationDetails>? Asking { get; set; }
    }
}
