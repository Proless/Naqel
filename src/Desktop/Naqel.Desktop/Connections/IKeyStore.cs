namespace Naqel.Desktop.Connections;

/// <summary>
/// Where the app keeps the API keys of the servers it connects to, by their connection's id (ADR-0020).
/// </summary>
internal interface IKeyStore
{
    /// <summary>Where the keys are, for the user: such as "the desktop's keyring".</summary>
    string Where { get; }

    /// <summary>The key of a connection, or <c>null</c> when none is kept.</summary>
    Task<string?> GetAsync(string connectionId, CancellationToken cancellationToken = default);

    /// <summary>Keeps a connection's key, replacing one kept.</summary>
    /// <param name="connectionId">The connection's id</param>
    /// <param name="label">What the key is, for a keyring that shows it, such as "Naqel: NAS"</param>
    /// <param name="key">The key</param>
    /// <param name="cancellationToken">Stops it</param>
    Task SetAsync(string connectionId, string label, string key, CancellationToken cancellationToken = default);

    /// <summary>Forgets a connection's key; nothing happens when none is kept.</summary>
    Task RemoveAsync(string connectionId, CancellationToken cancellationToken = default);
}
