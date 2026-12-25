using System.Runtime.CompilerServices;
using Naqel.Contracts;
using Naqel.Storage;

namespace Naqel.Application;

/// <summary>
/// How much room the locations have, as their storages last said it. A storage may be on another machine, so it's asked
/// every few minutes at most, however often a UI asks.
/// </summary>
/// <param name="time">The clock</param>
internal sealed class LocationSpaces(TimeProvider time)
{
    /// <summary>How long a storage's answer is kept.</summary>
    internal static readonly TimeSpan KeptFor = TimeSpan.FromMinutes(5);

    // By the storage, which a location gets anew when it changes, and held weakly, as it may be a plugin's
    private readonly ConditionalWeakTable<IStorage, Kept> _kept = [];

    /// <summary>How much room a storage has: what it said last, or, where that's too long ago, what it says now.</summary>
    /// <exception cref="Exception">The storage couldn't say; that isn't kept, so the next time asks it again</exception>
    public async Task<LocationSpace> OfAsync(IStorage storage, CancellationToken cancellationToken)
    {
        if (storage is not IStorageSpace measured)
        {
            return new LocationSpace();
        }
        if (_kept.TryGetValue(storage, out var kept) && time.GetUtcNow() - kept.Asked < KeptFor)
        {
            return kept.Space;
        }
        var space = await measured.GetSpaceAsync(cancellationToken).ConfigureAwait(false);
        var said = new LocationSpace { Available = space?.Available, Total = space?.Total };
        _kept.AddOrUpdate(storage, new Kept(said, time.GetUtcNow()));
        return said;
    }

    /// <summary>Has a storage asked again the next time, as its room changed much, such as once its trash is emptied.</summary>
    public void Forget(IStorage storage) => _kept.Remove(storage);

    private sealed record Kept(LocationSpace Space, DateTimeOffset Asked);
}
