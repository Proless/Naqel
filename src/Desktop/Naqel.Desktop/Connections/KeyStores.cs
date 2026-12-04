namespace Naqel.Desktop.Connections;

/// <summary>Where the app keeps servers' keys on the system it runs on (ADR-0020).</summary>
internal static class KeyStores
{
    /// <summary>
    /// The desktop's keyring on Linux when the session has one, and otherwise, as on Windows, an encrypted file in the
    /// data folder.
    /// </summary>
    public static async Task<IKeyStore> OpenAsync(string dataDirectory, CancellationToken cancellationToken = default) =>
        OperatingSystem.IsLinux() && await SecretServiceKeyStore.TryOpenAsync(dataDirectory, cancellationToken: cancellationToken).ConfigureAwait(false) is { } keyring
            ? keyring
            : new FileKeyStore(dataDirectory);
}
