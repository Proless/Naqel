namespace Naqel.Plugin.BitTorrent;

/// <summary>How a torrent runs (<see cref="TorrentRun"/>), which tests change.</summary>
internal sealed record TorrentRunOptions
{
    /// <summary>How its files are read and written.</summary>
    public TorrentStoreOptions Store { get; init; } = new();

    /// <summary>How often what it has is kept, for after a crash.</summary>
    public TimeSpan KeepInterval { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>How often what was written is put on the storage's disk.</summary>
    public TimeSpan FlushInterval { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>How long a torrent's trackers are waited for as it stops.</summary>
    public TimeSpan StopTime { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>How long one that shares waits before its storage is asked again, twice as long each time, and at most.</summary>
    public TimeSpan FirstWait { get; init; } = TimeSpan.FromSeconds(30);

    /// <inheritdoc cref="FirstWait"/>
    public TimeSpan LongestWait { get; init; } = TimeSpan.FromMinutes(5);

    /// <summary>How long one that downloads waits in the queue once its storage is gone.</summary>
    public TimeSpan RetryDelay { get; init; } = TimeSpan.FromMinutes(1);
}
