namespace Naqel.Data;

/// <summary>
/// Encrypts the secrets the database keeps, such as account tokens and secret settings, so they're never kept in plain
/// text. The host provides it: with the OS's secure storage on the desktop, and with data protection keys on the server.
/// </summary>
public interface ISecretProtector
{
    /// <summary>
    /// Encrypts <paramref name="value"/>.
    /// </summary>
    string Protect(string value);

    /// <summary>
    /// Decrypts what <see cref="Protect"/> returned.
    /// </summary>
    /// <exception cref="System.Security.Cryptography.CryptographicException">It can't be decrypted, such as when the key is gone</exception>
    string Unprotect(string value);
}
