using System;
using System.Linq;

namespace Naqel.Smb;

/// <summary>
/// How to reach a folder in a share on an SMB server: where it is, and who signs in.
/// </summary>
public sealed class SmbOptions
{
    private static readonly char[] Slashes = ['/', '\\'];

    /// <summary>
    /// Options for the share <paramref name="share"/> on the server at <paramref name="host"/>, signed in to as
    /// <paramref name="user"/>.
    /// </summary>
    /// <param name="host">The server's name or address, such as <c>nas.local</c></param>
    /// <param name="share">The share's name, such as <c>media</c></param>
    /// <param name="user">The user to sign in as</param>
    /// <param name="password">The user's password</param>
    /// <exception cref="ArgumentException">One is empty, or the host or the share has a folder with it</exception>
    public SmbOptions(string host, string share, string user, string password)
    {
        Host = Name(host, "server", nameof(host));
        Share = Name(share, "share", nameof(share));
        if (string.IsNullOrWhiteSpace(user))
        {
            throw new ArgumentException("The user is empty", nameof(user));
        }
        if (string.IsNullOrEmpty(password))
        {
            throw new ArgumentException("The password is empty", nameof(password));
        }
        User = user.Trim();
        Password = password;
    }

    /// <summary>The server's name or address.</summary>
    public string Host { get; }

    /// <summary>The server's port; 445 unless it says otherwise.</summary>
    public int Port { get; init; } = 445;

    /// <summary>The share's name.</summary>
    public string Share { get; }

    /// <summary>The user to sign in as.</summary>
    public string User { get; }

    /// <summary>The user's password.</summary>
    public string Password { get; }

    /// <summary>The Windows domain the user belongs to; empty for a user of the server's own.</summary>
    public string Domain { get; init; } = "";

    /// <summary>
    /// The folder in the share that is the storage, such as <c>films/new</c>, its slashes either way; empty for the whole share.
    /// </summary>
    public string Folder { get; init; } = "";

    /// <summary>How long connecting and each request may take.</summary>
    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// How long a connection stays open with nothing to do before it's closed; the next request opens one again.
    /// </summary>
    public TimeSpan IdleTimeout { get; init; } = TimeSpan.FromMinutes(2);

    // The folder as a relative path
    internal string FolderPath()
    {
        var path = string.Join("/", Folder.Split(Slashes, StringSplitOptions.RemoveEmptyEntries).Select(segment => segment.Trim()));
        return RelativePath.IsValid(path) ? path : throw new ArgumentException($"'{Folder}' isn't a folder in the share");
    }

    // As people paste them, such as \\nas.local
    private static string Name(string value, string what, string parameter)
    {
        var name = value?.Trim().Trim(Slashes) ?? "";
        if (name.Length == 0)
        {
            throw new ArgumentException($"The {what} is empty", parameter);
        }
        return name.IndexOfAny(Slashes) < 0 ? name : throw new ArgumentException($"'{value}' isn't only the {what}'s name", parameter);
    }
}
