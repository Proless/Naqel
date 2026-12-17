using System;

namespace Naqel.Sftp;

/// <summary>
/// How to reach a folder on an SSH server: where it is, who signs in and how, and which host key the server must have.
/// </summary>
public sealed class SftpOptions
{
    /// <summary>
    /// Options for the server at <paramref name="host"/>, signed in to as <paramref name="user"/>.
    /// </summary>
    /// <param name="host">The server's name or address, such as <c>nas.local</c></param>
    /// <param name="user">The user to sign in as</param>
    /// <exception cref="ArgumentException">The host or the user is empty</exception>
    public SftpOptions(string host, string user)
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            throw new ArgumentException("The host is empty", nameof(host));
        }
        if (string.IsNullOrWhiteSpace(user))
        {
            throw new ArgumentException("The user is empty", nameof(user));
        }
        Host = host.Trim();
        User = user.Trim();
    }

    /// <summary>The server's name or address.</summary>
    public string Host { get; }

    /// <summary>The server's port; 22 unless it says otherwise.</summary>
    public int Port { get; init; } = 22;

    /// <summary>The user to sign in as.</summary>
    public string User { get; }

    /// <summary>The user's password, for signing in with one, or <c>null</c>.</summary>
    public string? Password { get; init; }

    /// <summary>
    /// A private key to sign in with, as its text in OpenSSH's or PEM's format, such as what
    /// <c>~/.ssh/id_ed25519</c> holds, or <c>null</c>.
    /// </summary>
    public string? PrivateKey { get; init; }

    /// <summary>The passphrase of <see cref="PrivateKey"/>, if it has one.</summary>
    public string? PrivateKeyPassphrase { get; init; }

    /// <summary>
    /// The SHA-256 fingerprint of the server's host key, as <c>ssh-keygen -l</c> shows it, such as
    /// <c>SHA256:uNiVztksCsDhcc0u9e8BujQXVUpKZIDTMczCvj3tD2s</c>; a server with another key is refused. <c>null</c>
    /// trusts any key; <see cref="SftpStorage.HostKeyFingerprint"/> then says which the server had, to keep it.
    /// </summary>
    public string? HostKeyFingerprint { get; init; }

    /// <summary>
    /// The folder on the server that is the storage, absolute, such as <c>/srv/media</c>, or relative to the user's home
    /// folder; empty for the home folder itself.
    /// </summary>
    public string Folder { get; init; } = "";

    /// <summary>How long connecting and each request may take.</summary>
    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// How long the connection stays open with nothing to do before it's closed; the next request opens it again.
    /// </summary>
    public TimeSpan IdleTimeout { get; init; } = TimeSpan.FromMinutes(2);

    /// <summary>
    /// Whether <paramref name="fingerprint"/> names the same key as <paramref name="expected"/>, both as
    /// <c>ssh-keygen -l</c> shows them, with or without <c>SHA256:</c> and the base64 padding.
    /// </summary>
    public static bool SameFingerprint(string expected, string fingerprint)
    {
        ArgumentNullException.ThrowIfNull(expected);
        ArgumentNullException.ThrowIfNull(fingerprint);
        return string.Equals(Normalize(expected), Normalize(fingerprint), StringComparison.Ordinal);
    }

    internal static string Normalize(string fingerprint)
    {
        var text = fingerprint.Trim();
        if (text.StartsWith("SHA256:", StringComparison.OrdinalIgnoreCase))
        {
            text = text.Substring("SHA256:".Length);
        }
        return text.TrimEnd('=');
    }
}
