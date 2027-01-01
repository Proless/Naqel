using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Renci.SshNet;
using Renci.SshNet.Common;
using Renci.SshNet.Sftp;

namespace Naqel.Sftp;

/// <summary>
/// A connection to an SFTP server through SSH.NET, its errors told as <see cref="TransferException"/>s.
/// </summary>
internal sealed class SshNetConnection : ISftpConnection
{
    private readonly SftpClient _client;

    private SshNetConnection(SftpClient client) => _client = client;

    public bool IsConnected
    {
        get
        {
            try
            {
                return _client.IsConnected;
            }
            catch (ObjectDisposedException)
            {
                // A broken one is closed while others may still have a file open over it, and ask
                return false;
            }
        }
    }

    /// <summary>
    /// Connects to the server <paramref name="options"/> name, tells <paramref name="hostKey"/> the fingerprint of its
    /// host key, refuses one that isn't the one expected, and signs in.
    /// </summary>
    public static async Task<ISftpConnection> ConnectAsync(SftpOptions options, Action<string> hostKey, CancellationToken cancellationToken)
    {
        var methods = new List<AuthenticationMethod>();
        if (!string.IsNullOrEmpty(options.PrivateKey))
        {
            methods.Add(new PrivateKeyAuthenticationMethod(options.User, KeyOf(options)));
        }
        if (!string.IsNullOrEmpty(options.Password))
        {
            methods.Add(new PasswordAuthenticationMethod(options.User, options.Password));
            // Some servers ask for the password as a question
            var interactive = new KeyboardInteractiveAuthenticationMethod(options.User);
            interactive.AuthenticationPrompt += (_, e) =>
            {
                foreach (var prompt in e.Prompts)
                {
                    prompt.Response = options.Password;
                }
            };
            methods.Add(interactive);
        }

        var info = new ConnectionInfo(options.Host, options.Port, options.User, [.. methods]) { Timeout = options.Timeout };
        var client = new SftpClient(info) { OperationTimeout = options.Timeout };
        string? refused = null;
        client.HostKeyReceived += (_, e) =>
        {
            var fingerprint = "SHA256:" + SftpOptions.Normalize(e.FingerPrintSHA256);
            hostKey(fingerprint);
            e.CanTrust = options.HostKeyFingerprint is not { Length: > 0 } expected || SftpOptions.SameFingerprint(expected, fingerprint);
            if (!e.CanTrust)
            {
                refused = fingerprint;
            }
        };
        try
        {
            await client.ConnectAsync(cancellationToken).ConfigureAwait(false);
            return new SshNetConnection(client);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            client.Dispose();
            if (refused != null)
            {
                throw new TransferException(
                    $"The server's host key ({refused}) doesn't match the saved fingerprint ({options.HostKeyFingerprint}). If the server was reinstalled, update the fingerprint. Otherwise, the connection may be intercepted",
                    TransferErrorKind.AccessDenied, side: TransferSide.Unknown, innerException: ex);
            }
            throw Map(ex, $"{options.Host}:{options.Port}", gone: false);
        }
    }

    /// <summary>
    /// The fingerprint of the server's host key, for which nothing is signed in with: the connection ends as the server has
    /// shown it.
    /// </summary>
    public static async Task<string> ReadHostKeyAsync(SftpOptions options, CancellationToken cancellationToken)
    {
        var info = new ConnectionInfo(options.Host, options.Port, options.User, new NoneAuthenticationMethod(options.User)) { Timeout = options.Timeout };
        using var client = new SftpClient(info);
        string? fingerprint = null;
        client.HostKeyReceived += (_, e) =>
        {
            fingerprint = "SHA256:" + SftpOptions.Normalize(e.FingerPrintSHA256);
            e.CanTrust = false;
        };
        try
        {
            await client.ConnectAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // It was refused once it was shown, as meant
            if (fingerprint == null)
            {
                throw Map(ex, $"{options.Host}:{options.Port}", gone: false);
            }
        }
        return fingerprint ?? throw new TransferException($"{options.Host}:{options.Port} showed no host key", TransferErrorKind.Protocol);
    }

    private static PrivateKeyFile KeyOf(SftpOptions options)
    {
        try
        {
            // Pasted keys may come with Windows line ends or without the last one
            var text = options.PrivateKey!.Replace("\r\n", "\n").Trim() + "\n";
            using var key = new MemoryStream(Encoding.UTF8.GetBytes(text));
            return string.IsNullOrEmpty(options.PrivateKeyPassphrase) ? new PrivateKeyFile(key) : new PrivateKeyFile(key, options.PrivateKeyPassphrase);
        }
        catch (Exception ex) when (ex is SshException or ArgumentException or InvalidOperationException or FormatException or NotSupportedException)
        {
            throw new ArgumentException($"The private key can't be read: {ex.Message}", nameof(options), ex);
        }
    }

    public Task<SftpEntry?> GetAsync(string path, CancellationToken cancellationToken) => RunAsync(path, async () =>
    {
        try
        {
            var attributes = await _client.GetAttributesAsync(path, cancellationToken).ConfigureAwait(false);
            return (SftpEntry?)EntryOf(NameOf(path), attributes);
        }
        catch (SftpPathNotFoundException)
        {
            return null;
        }
    });

    public Task<IReadOnlyList<SftpEntry>> ListAsync(string path, CancellationToken cancellationToken) => RunAsync(path, async () =>
    {
        var entries = new List<SftpEntry>();
        await foreach (var file in _client.ListDirectoryAsync(path, cancellationToken).ConfigureAwait(false))
        {
            if (file.Name is "." or "..")
            {
                continue;
            }
            // A link is what it points to; one that points nowhere isn't listed
            if (file.IsSymbolicLink)
            {
                try
                {
                    var target = await _client.GetAttributesAsync(file.FullName, cancellationToken).ConfigureAwait(false);
                    entries.Add(EntryOf(file.Name, target));
                }
                catch (SftpPathNotFoundException)
                {
                }
                continue;
            }
            entries.Add(EntryOf(file.Name, file.Attributes));
        }
        return (IReadOnlyList<SftpEntry>)entries;
    });

    public Task<IReadOnlyList<SftpOwnEntry>> ListOwnAsync(string path, CancellationToken cancellationToken) => RunAsync(path, async () =>
    {
        var entries = new List<SftpOwnEntry>();
        await foreach (var file in _client.ListDirectoryAsync(path, cancellationToken).ConfigureAwait(false))
        {
            if (file.Name is not ("." or ".."))
            {
                // A folder's list says what each entry is itself. SSH.NET resolves the links in every path it's given, so
                // deleting a link by its path would delete the file it leads to; an entry of a list is deleted as it is
                entries.Add(new SftpOwnEntry(file.Name, file.IsDirectory && !file.IsSymbolicLink, token => RunAsync(file.FullName, async () =>
                {
                    await file.DeleteAsync(token).ConfigureAwait(false);
                    return true;
                })));
            }
        }
        return (IReadOnlyList<SftpOwnEntry>)entries;
    });

    public Task<Stream> OpenReadAsync(string path, long offset, CancellationToken cancellationToken) => RunAsync(path, async () =>
    {
        var stream = await _client.OpenAsync(path, FileMode.Open, FileAccess.Read, cancellationToken).ConfigureAwait(false);
        stream.Seek(offset, SeekOrigin.Begin);
        return (Stream)new MappedStream(this, stream, path);
    });

    public Task<Stream> OpenWriteAsync(string path, bool create, long offset, CancellationToken cancellationToken) => RunAsync(path, async () =>
    {
        var stream = await _client.OpenAsync(path, create ? FileMode.CreateNew : FileMode.Open, FileAccess.Write, cancellationToken).ConfigureAwait(false);
        stream.Seek(offset, SeekOrigin.Begin);
        return (Stream)new MappedStream(this, stream, path);
    });

    public Task SetModifiedAsync(string path, DateTimeOffset modified, CancellationToken cancellationToken) => RunAsync(path, async () =>
    {
        var attributes = await _client.GetAttributesAsync(path, cancellationToken).ConfigureAwait(false);
        attributes.LastWriteTimeUtc = modified.UtcDateTime;
        await Task.Run(() => _client.SetAttributes(path, attributes), cancellationToken).ConfigureAwait(false);
        return true;
    });

    public Task CreateFolderAsync(string path, CancellationToken cancellationToken) =>
        RunAsync(path, async () =>
        {
            await _client.CreateDirectoryAsync(path, cancellationToken).ConfigureAwait(false);
            return true;
        });

    public Task DeleteFileAsync(string path, CancellationToken cancellationToken) =>
        RunAsync(path, async () =>
        {
            await _client.DeleteFileAsync(path, cancellationToken).ConfigureAwait(false);
            return true;
        });

    public Task DeleteFolderAsync(string path, CancellationToken cancellationToken) =>
        RunAsync(path, async () =>
        {
            await _client.DeleteDirectoryAsync(path, cancellationToken).ConfigureAwait(false);
            return true;
        });

    public Task<(long Available, long Total)?> GetSpaceAsync(string path, CancellationToken cancellationToken) => RunAsync(path, async () =>
    {
        try
        {
            var status = await _client.GetStatusAsync(path, cancellationToken).ConfigureAwait(false);
            // Counted in fragments, the file system's smallest unit
            return ((long Available, long Total)?)((long)status.AvailableBlocks * (long)status.BlockSize, (long)status.TotalBlocks * (long)status.BlockSize);
        }
        catch (NotSupportedException)
        {
            return null;
        }
    });

    public Task MoveAsync(string from, string to, CancellationToken cancellationToken) => RunAsync(from, async () =>
    {
        // SSH.NET resolves the links in every path it's given, so renaming a link by its path would rename the file it leads to.
        // An entry of a folder's list is moved as it is, but a long list for each of many files takes long, so it's only asked
        // for where there's a link
        if (!await IsLinkAsync(from, cancellationToken).ConfigureAwait(false))
        {
            await _client.RenameFileAsync(from, to, cancellationToken).ConfigureAwait(false);
            return true;
        }
        await foreach (var file in _client.ListDirectoryAsync(FolderOf(from), cancellationToken).ConfigureAwait(false))
        {
            if (file.Name == NameOf(from))
            {
                await Task.Run(() => file.MoveTo(to), cancellationToken).ConfigureAwait(false);
                return true;
            }
        }
        throw new SftpPathNotFoundException($"'{from}' not found");
    });

    // Whether there's a link at a path itself, or nothing: one leads elsewhere than its folder and name say, or nowhere
    private async Task<bool> IsLinkAsync(string path, CancellationToken cancellationToken)
    {
        try
        {
            var file = await _client.GetAsync(path, cancellationToken).ConfigureAwait(false);
            var folder = await _client.GetAsync(FolderOf(path), cancellationToken).ConfigureAwait(false);
            return file.IsSymbolicLink || file.FullName != folder.FullName.TrimEnd('/') + "/" + NameOf(path);
        }
        catch (SftpPathNotFoundException)
        {
            return true;
        }
    }

    public Task RenameAsync(string from, string to, bool replace, CancellationToken cancellationToken) => RunAsync(from, async () =>
    {
        if (!replace)
        {
            await _client.RenameFileAsync(from, to, cancellationToken).ConfigureAwait(false);
            return true;
        }
        // OpenSSH's rename that replaces, at once; a server without it throws NotSupportedException
        _client.RenameFile(from, to, isPosix: true);
        return true;
    });

    public void Dispose() => _client.Dispose();

    private static SftpEntry EntryOf(string name, SftpFileAttributes attributes) =>
        new(name, attributes.IsDirectory, attributes.Size, new DateTimeOffset(DateTime.SpecifyKind(attributes.LastWriteTimeUtc, DateTimeKind.Utc)));

    private static string FolderOf(string path) => path.LastIndexOf('/') switch
    {
        < 0 => ".",
        0 => "/",
        var slash => path.Substring(0, slash)
    };

    private static string NameOf(string path) => path.Substring(path.LastIndexOf('/') + 1);

    private async Task<T> RunAsync<T>(string path, Func<Task<T>> operation)
    {
        try
        {
            return await operation().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not TransferException)
        {
            throw Failure(ex, path);
        }
    }

    private Exception Failure(Exception error, string what) => Map(error, what, !IsConnected);

    /// <summary>
    /// What went wrong, as the engine understands it: what can be tried again, and what can't. Where the connection is
    /// <paramref name="gone"/>, that's why, whatever SSH.NET made of it: it even throws an
    /// <see cref="ArgumentNullException"/> where it's closed at the wrong moment.
    /// </summary>
    internal static Exception Map(Exception error, string what, bool gone) => error switch
    {
        SftpPathNotFoundException => new TransferException($"'{what}' not found", TransferErrorKind.NotFound, innerException: error),
        SftpPermissionDeniedException => new TransferException($"The server doesn't allow this on '{what}'", TransferErrorKind.AccessDenied, innerException: error),
        SshAuthenticationException => new TransferException("The server refused the user name, password or key", TransferErrorKind.Unauthorized, innerException: error),
        SshOperationTimeoutException or TimeoutException => new TransferException($"The server didn't respond in time ({what})", TransferErrorKind.Timeout, isTransient: true, innerException: error),
        SshConnectionException or SocketException or IOException or InvalidOperationException or
            // Without a type of their own, and also while it connects
            SshException { Message: "Connection was closed by the server." or "Channel was closed." } => Lost(error),
        SftpException => Refused(error, what),
        _ when gone => Lost(error),
        SshException => Refused(error, what),
        _ => error
    };

    private static TransferException Lost(Exception error) =>
        new($"The connection to the server failed: {error.Message}", TransferErrorKind.Network, isTransient: true, innerException: error);

    private static TransferException Refused(Exception error, string what) =>
        new($"The server refused it ({what}): {error.Message}", TransferErrorKind.Protocol, innerException: error);

    /// <summary>
    /// A file open on the server, its errors told as <see cref="TransferException"/>s.
    /// </summary>
    private sealed class MappedStream(SshNetConnection connection, SftpFileStream inner, string path) : Stream
    {
        public override bool CanRead => inner.CanRead;

        public override bool CanSeek => inner.CanSeek;

        public override bool CanWrite => inner.CanWrite;

        public override long Length => Run(() => inner.Length);

        public override long Position
        {
            get => inner.Position;
            set => inner.Position = value;
        }

        public override int Read(byte[] buffer, int offset, int count) => Run(() => inner.Read(buffer, offset, count));

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            Stream.ValidateBufferArguments(buffer, offset, count);
            return ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            try
            {
                return await inner.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException and not TransferException)
            {
                throw connection.Failure(ex, path);
            }
        }

        public override void Write(byte[] buffer, int offset, int count) => Run(() =>
        {
            inner.Write(buffer, offset, count);
            return true;
        });

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            Stream.ValidateBufferArguments(buffer, offset, count);
            return WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
        }

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            try
            {
                await inner.WriteAsync(buffer, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException and not TransferException)
            {
                throw connection.Failure(ex, path);
            }
        }

        public override void Flush() => Run(() =>
        {
            inner.Flush();
            return true;
        });

        public override async Task FlushAsync(CancellationToken cancellationToken)
        {
            try
            {
                await inner.FlushAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException and not TransferException)
            {
                throw connection.Failure(ex, path);
            }
        }

        public override long Seek(long offset, SeekOrigin origin) => Run(() => inner.Seek(offset, origin));

        public override void SetLength(long value) => Run(() =>
        {
            inner.SetLength(value);
            return true;
        });

        protected override void Dispose(bool disposing)
        {
            var writes = inner.CanWrite;
            try
            {
                if (disposing)
                {
                    inner.Dispose();
                }
            }
            catch (Exception ex)
            {
                // SSH.NET tells the server, which may be gone. What was read stands all the same; what was written may not
                if (writes)
                {
                    throw connection.Failure(ex, path);
                }
            }
            finally
            {
                base.Dispose(disposing);
            }
        }

        private T Run<T>(Func<T> operation)
        {
            try
            {
                return operation();
            }
            catch (Exception ex) when (ex is not OperationCanceledException and not TransferException)
            {
                throw connection.Failure(ex, path);
            }
        }
    }
}
