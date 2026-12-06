namespace Naqel.Desktop.Connections;

/// <summary>
/// A Naqel Server the desktop app can show instead of this computer's Naqel (ADR-0020). Its API key, if it has a
/// password, is kept apart, in an <see cref="IKeyStore"/>.
/// </summary>
/// <param name="Id">The app's own id for it</param>
/// <param name="Name">What the user calls it, such as "NAS"</param>
/// <param name="Address">Its address, such as <c>http://nas:8080/</c></param>
internal sealed record ServerConnection(string Id, string Name, Uri Address)
{
    /// <summary>The server's id of the app's API key, to remove it when the server is forgotten; <c>null</c> without one.</summary>
    public string? KeyId { get; init; }
}
