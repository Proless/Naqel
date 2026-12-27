namespace Naqel.Plugin.BitTorrent;

/// <summary>How a torrent runs (<see cref="TorrentRun"/>), which tests change.</summary>
internal sealed record TorrentRunOptions
{
    /// <summary>How its files are read and written.</summary>
    public TorrentStoreOptions Store { get; init; } = new();

    /// <summary>How often it looks at how the torrent goes, if nothing has it look before.</summary>
    public TimeSpan Interval { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>How often what it has is kept, for after a crash.</summary>
    public TimeSpan KeepInterval { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>How often what was written is put on the storage's disk.</summary>
    public TimeSpan FlushInterval { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>How long one that has shared enough waits at most for its peers to get the last of what it sent them.</summary>
    public TimeSpan LastWait { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>
    /// How much of a file that's saved while it's downloaded is kept back at most as long as its next piece is missing, and
    /// has to be there before the file is begun.
    /// </summary>
    public long Reserve { get; init; } = 4 * 1024 * 1024;

    /// <summary>How long a server that takes a file gets nothing at most, while there's some of what's kept back.</summary>
    public TimeSpan ReserveInterval { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>How much of what's kept back it gets then.</summary>
    public int ReserveStep { get; init; } = 16 * 1024;

    /// <summary>How long a file whose saving broke off waits before it's sent again.</summary>
    public TimeSpan SendAgainAfter { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>How long a torrent's trackers are waited for as it stops.</summary>
    public TimeSpan StopTime { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>How long one that shares waits before its storage is asked again, twice as long each time, and at most.</summary>
    public TimeSpan FirstWait { get; init; } = TimeSpan.FromSeconds(30);

    /// <inheritdoc cref="FirstWait"/>
    public TimeSpan LongestWait { get; init; } = TimeSpan.FromMinutes(5);

    /// <summary>How long one that downloads waits in the queue once its storage is gone.</summary>
    public TimeSpan RetryDelay { get; init; } = TimeSpan.FromMinutes(1);
}
