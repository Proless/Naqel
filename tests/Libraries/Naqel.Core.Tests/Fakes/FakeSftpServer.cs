extern alias sftp;

using sftp::Naqel.Sftp;

namespace Naqel.Core.Tests.Fakes;

/// <summary>
/// An SFTP server in memory, below <see cref="SftpStorage"/>'s connection: folders and files by their paths on the
/// server, a home folder that relative paths start from, a user with a password or a key, a host key, and connections
/// that can be broken, as the real one tells it, with <see cref="TransferException"/>s.
/// </summary>
public sealed class FakeSftpServer
{
    public const string Home = "/home/me";
    public const string HostKey = "SHA256:uNiVztksCsDhcc0u9e8BujQXVUpKZIDTMczCvj3tD2s";

    private readonly object _lock = new();
    private readonly Dictionary<string, Node> _nodes = new(StringComparer.Ordinal) { ["/"] = Node.Folder(), ["/home"] = Node.Folder(), [Home] = Node.Folder() };
    private readonly List<Connection> _connections = [];

    public string User { get; init; } = "me";

    public string Password { get; init; } = "secret";

    public string? Key { get; init; }

    /// <summary>The host key's fingerprint the server shows.</summary>
    public string Fingerprint { get; set; } = HostKey;

    /// <summary>Whether the server speaks OpenSSH's rename that replaces a file.</summary>
    public bool PosixRename { get; init; } = true;

    /// <summary>The room on its disk, or <c>null</c> for a server without OpenSSH's <c>statvfs</c>.</summary>
    public (long Available, long Total)? Space { get; set; } = (5_000, 8_000);

    /// <summary>The paths it was asked how much room there is at.</summary>
    public List<string> SpaceAsked { get; } = [];

    /// <summary>How many times it was connected to.</summary>
    public int Connects { get; private set; }

    /// <summary>The connections open now.</summary>
    public int Open
    {
        get
        {
            lock (_lock)
            {
                return _connections.Count(connection => connection.IsConnected);
            }
        }
    }

    /// <summary>Makes the next writes fail after this many bytes, as a connection that breaks.</summary>
    public long? BreakWritesAfter { get; set; }

    /// <summary>Whether the server lets a client set when a file last changed.</summary>
    public bool SetsTimes { get; init; } = true;

    /// <summary>Makes the next rename the last that comes over its connection: it's done, but its answer is lost.</summary>
    public bool LosesRenameAnswer { get; set; }

    /// <summary>The connect function <see cref="SftpStorage"/> takes.</summary>
    internal async Task<ISftpConnection> ConnectAsync(SftpOptions options, Action<string> hostKey, CancellationToken cancellationToken)
    {
        await Task.Yield();
        cancellationToken.ThrowIfCancellationRequested();
        hostKey(Fingerprint);
        if (options.HostKeyFingerprint is { Length: > 0 } expected && !SftpOptions.SameFingerprint(expected, Fingerprint))
        {
            throw new TransferException($"The server's host key ({Fingerprint}) doesn't match the saved fingerprint ({expected})", TransferErrorKind.AccessDenied);
        }
        var signedIn = options.User == User &&
            ((options.Password != null && options.Password == Password) || (Key != null && options.PrivateKey == Key));
        if (!signedIn)
        {
            throw new TransferException("The server refused the user name, password or key", TransferErrorKind.Unauthorized);
        }
        var connection = new Connection(this);
        lock (_lock)
        {
            Connects++;
            _connections.Add(connection);
        }
        return connection;
    }

    /// <summary>Breaks every open connection, as a network that went away.</summary>
    public void Disconnect()
    {
        lock (_lock)
        {
            foreach (var connection in _connections)
            {
                connection.IsConnected = false;
            }
        }
    }

    public void AddFile(string path, byte[] content, DateTimeOffset? modified = null)
    {
        lock (_lock)
        {
            var full = Full(path);
            AddFolders(Parent(full));
            _nodes[full] = Node.File(content, modified ?? DateTimeOffset.UtcNow);
        }
    }

    public void AddFolder(string path)
    {
        lock (_lock)
        {
            AddFolders(Full(path));
        }
    }

    /// <summary>Makes a link at <paramref name="path"/> to <paramref name="target"/>, which needn't be there.</summary>
    public void AddLink(string path, string target)
    {
        lock (_lock)
        {
            var full = Full(path);
            AddFolders(Parent(full));
            _nodes[full] = Node.Link(Full(target));
        }
    }

    public byte[]? FileAt(string path)
    {
        lock (_lock)
        {
            return _nodes.TryGetValue(Full(path), out var node) && !node.IsFolder ? node.Content.ToArray() : null;
        }
    }

    public bool Exists(string path)
    {
        lock (_lock)
        {
            return _nodes.ContainsKey(Full(path));
        }
    }

    /// <summary>Every path under <paramref name="folder"/>, in order.</summary>
    public List<string> PathsUnder(string folder)
    {
        var prefix = Full(folder).TrimEnd('/') + "/";
        lock (_lock)
        {
            return [.. _nodes.Keys.Where(path => path.StartsWith(prefix, StringComparison.Ordinal)).Select(path => path.Substring(prefix.Length)).OrderBy(path => path, StringComparer.Ordinal)];
        }
    }

    private void AddFolders(string full)
    {
        if (full == "/")
        {
            return;
        }
        AddFolders(Parent(full));
        if (!_nodes.ContainsKey(full))
        {
            _nodes[full] = Node.Folder();
        }
    }

    // Where a path is once the links on the way are followed, and the last one too, or not to get the link itself
    private string Real(string path, bool followLast = true)
    {
        var real = "/";
        var names = Full(path).Split('/', StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < names.Length; i++)
        {
            real = real == "/" ? "/" + names[i] : real + "/" + names[i];
            if ((followLast || i < names.Length - 1) && _nodes.TryGetValue(real, out var node) && node.Target is { } target)
            {
                real = Real(target);
            }
        }
        return real;
    }

    private static string Full(string path) => path == "." ? Home : path.StartsWith("/", StringComparison.Ordinal) ? path : Home + "/" + path;

    private static string Parent(string full)
    {
        var slash = full.LastIndexOf('/');
        return slash <= 0 ? "/" : full.Substring(0, slash);
    }

    private sealed class Node
    {
        public bool IsFolder { get; private init; }

        /// <summary>Where a link leads, or <c>null</c> for anything else.</summary>
        public string? Target { get; private init; }

        public MemoryStream Content { get; } = new();

        public DateTimeOffset Modified { get; set; }

        public static Node Folder() => new() { IsFolder = true, Modified = DateTimeOffset.UtcNow };

        public static Node Link(string target) => new() { Target = target, Modified = DateTimeOffset.UtcNow };

        public static Node File(byte[] content, DateTimeOffset modified)
        {
            var node = new Node { Modified = modified };
            node.Content.Write(content, 0, content.Length);
            return node;
        }
    }

    private sealed class Connection(FakeSftpServer server) : ISftpConnection
    {
        public bool IsConnected { get; set; } = true;

        public Task<SftpEntry?> GetAsync(string path, CancellationToken cancellationToken) => Run(() =>
        {
            return server._nodes.TryGetValue(server.Real(path), out var node) ? EntryOf(Full(path), node) : null;
        });

        public Task<IReadOnlyList<SftpEntry>> ListAsync(string path, CancellationToken cancellationToken) => ListAsync(path, follow: true);

        public async Task<IReadOnlyList<SftpOwnEntry>> ListOwnAsync(string path, CancellationToken cancellationToken) =>
            [.. (await ListAsync(path, follow: false)).Select(entry => new SftpOwnEntry(entry.Name, entry.IsFolder, _ =>
                DeleteAsync(server.Real(path).TrimEnd('/') + "/" + entry.Name, entry.IsFolder)))];

        private Task<IReadOnlyList<SftpEntry>> ListAsync(string path, bool follow) => Run(() =>
        {
            var full = server.Real(path);
            if (!server._nodes.TryGetValue(full, out var folder) || !folder.IsFolder)
            {
                throw new TransferException($"'{path}' not found", TransferErrorKind.NotFound);
            }
            return (IReadOnlyList<SftpEntry>)[.. server._nodes.Keys.Where(key => key != "/" && Parent(key) == full)
                .Select(key => server._nodes.TryGetValue(follow ? server.Real(key) : key, out var node) ? EntryOf(key, node) : null).OfType<SftpEntry>()];
        });

        public Task<Stream> OpenReadAsync(string path, long offset, CancellationToken cancellationToken) => Run(() =>
        {
            var reader = new FileReader(server, this, FileNode(path));
            reader.Seek(offset, SeekOrigin.Begin);
            return (Stream)reader;
        });

        public Task<Stream> OpenWriteAsync(string path, bool create, long offset, CancellationToken cancellationToken) => Run(() =>
        {
            var full = Full(path);
            if (create)
            {
                if (!server._nodes.TryGetValue(Parent(full), out var parent) || !parent.IsFolder)
                {
                    throw new TransferException($"'{path}' not found", TransferErrorKind.NotFound);
                }
                if (server._nodes.ContainsKey(full))
                {
                    throw new TransferException($"The server refused it ({path})", TransferErrorKind.Protocol);
                }
                server._nodes[full] = Node.File([], DateTimeOffset.UtcNow);
            }
            return (Stream)new FileWriter(server, this, FileNode(path), offset);
        });

        public Task<(long Available, long Total)?> GetSpaceAsync(string path, CancellationToken cancellationToken) => Run(() =>
        {
            var full = Full(path);
            if (!server._nodes.ContainsKey(full))
            {
                throw new TransferException($"'{path}' not found", TransferErrorKind.NotFound);
            }
            server.SpaceAsked.Add(full);
            return server.Space;
        });

        public Task SetModifiedAsync(string path, DateTimeOffset modified, CancellationToken cancellationToken) => Run(() =>
        {
            if (!server.SetsTimes)
            {
                throw new TransferException($"The server doesn't allow this on '{path}'", TransferErrorKind.AccessDenied);
            }
            server._nodes[server.Real(path)].Modified = modified;
            return true;
        });

        public Task CreateFolderAsync(string path, CancellationToken cancellationToken) => Run(() =>
        {
            var full = Full(path);
            if (server._nodes.ContainsKey(full) || !server._nodes.TryGetValue(Parent(full), out var parent) || !parent.IsFolder)
            {
                throw new TransferException($"The server refused it ({path})", TransferErrorKind.Protocol);
            }
            server._nodes[full] = Node.Folder();
            return true;
        });

        // By its path, SSH.NET deletes what a link leads to
        public Task DeleteFileAsync(string path, CancellationToken cancellationToken) => DeleteAsync(server.Real(path), folder: false);

        public Task DeleteFolderAsync(string path, CancellationToken cancellationToken) => DeleteAsync(server.Real(path), folder: true);

        private Task DeleteAsync(string full, bool folder) => Run(() =>
        {
            if (!server._nodes.TryGetValue(full, out var node) || node.IsFolder != folder)
            {
                throw new TransferException($"'{full}' not found", TransferErrorKind.NotFound);
            }
            if (folder && server._nodes.Keys.Any(key => key != full && key.StartsWith(full + "/", StringComparison.Ordinal)))
            {
                throw new TransferException($"The server refused it ({full}): the folder isn't empty", TransferErrorKind.Protocol);
            }
            server._nodes.Remove(full);
            return true;
        });

        // By its path, SSH.NET renames what a link leads to
        public Task RenameAsync(string from, string to, bool replace, CancellationToken cancellationToken) => RenameAsync(from, server.Real(from), to, replace);

        public Task MoveAsync(string from, string to, CancellationToken cancellationToken) => RenameAsync(from, server.Real(from, followLast: false), to, replace: false);

        private Task RenameAsync(string from, string source, string to, bool replace) => Run(() =>
        {
            var target = server.Real(to);
            if (!server._nodes.ContainsKey(source))
            {
                throw new TransferException($"'{from}' not found", TransferErrorKind.NotFound);
            }
            if (replace && !server.PosixRename)
            {
                throw new NotSupportedException("The server has no posix-rename");
            }
            // OpenSSH's rename that replaces replaces no folder with a file either
            if (server._nodes.TryGetValue(target, out var there) && (!replace || there.IsFolder))
            {
                throw new TransferException($"The server refused it ({from})", TransferErrorKind.Protocol);
            }
            foreach (var key in server._nodes.Keys.Where(key => key == source || key.StartsWith(source + "/", StringComparison.Ordinal)).ToList())
            {
                var node = server._nodes[key];
                server._nodes.Remove(key);
                server._nodes[target + key.Substring(source.Length)] = node;
            }
            if (server.LosesRenameAnswer)
            {
                server.LosesRenameAnswer = false;
                IsConnected = false;
                throw new TransferException("The connection to the server failed", TransferErrorKind.Network, isTransient: true);
            }
            return true;
        });

        public void Dispose() => IsConnected = false;

        private Node FileNode(string path) =>
            server._nodes.TryGetValue(server.Real(path), out var node) && !node.IsFolder
                ? node
                : throw new TransferException($"'{path}' not found", TransferErrorKind.NotFound);

        private static SftpEntry EntryOf(string full, Node node) =>
            new(full == "/" ? "/" : full.Substring(full.LastIndexOf('/') + 1), node.IsFolder, node.IsFolder ? 0 : node.Content.Length, node.Modified);

        private Task<T> Run<T>(Func<T> operation)
        {
            lock (server._lock)
            {
                if (!IsConnected)
                {
                    return Task.FromException<T>(new TransferException("The connection to the server failed", TransferErrorKind.Network, isTransient: true));
                }
                try
                {
                    return Task.FromResult(operation());
                }
                catch (Exception ex) when (ex is TransferException or NotSupportedException)
                {
                    return Task.FromException<T>(ex);
                }
            }
        }
    }

    // Reads a file from its own position, and far ahead, which it keeps until it's moved away from there, as SSH.NET does
    private sealed class FileReader(FakeSftpServer server, Connection connection, Node node) : Stream
    {
        private long _position;
        private byte[]? _ahead;
        private long _aheadFrom;

        public override bool CanRead => true;

        public override bool CanSeek => true;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => _position;
            set => Seek(value, SeekOrigin.Begin);
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            lock (server._lock)
            {
                if (!connection.IsConnected)
                {
                    throw new TransferException("The connection to the server failed", TransferErrorKind.Network, isTransient: true);
                }
                if (_ahead == null || _aheadFrom + _ahead.Length == _position)
                {
                    _aheadFrom = _position;
                    _ahead = [.. node.Content.ToArray().Skip((int)Math.Min(_position, int.MaxValue)).Take(100_000)];
                }
                var read = (int)Math.Min(count, _aheadFrom + _ahead.Length - _position);
                Array.Copy(_ahead, _position - _aheadFrom, buffer, offset, read);
                _position += read;
                return read;
            }
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            Assert.Equal(SeekOrigin.Begin, origin);
            if (_ahead != null && (offset < _position || offset > _aheadFrom + _ahead.Length))
            {
                _ahead = null;
            }
            return _position = offset;
        }

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Flush()
        {
        }
    }

    // Writes into a file at its own position, as a handle on the server does
    private sealed class FileWriter(FakeSftpServer server, Connection connection, Node node, long position) : Stream
    {
        public override bool CanRead => false;

        public override bool CanSeek => true;

        public override bool CanWrite => true;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => position;
            set => position = value;
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            lock (server._lock)
            {
                if (!connection.IsConnected)
                {
                    throw new TransferException("The connection to the server failed", TransferErrorKind.Network, isTransient: true);
                }
                if (server.BreakWritesAfter is long left)
                {
                    if (left < count)
                    {
                        count = (int)left;
                        server.BreakWritesAfter = null;
                        WriteAt(buffer, offset, count);
                        server.Disconnect();
                        throw new TransferException("The connection to the server failed", TransferErrorKind.Network, isTransient: true);
                    }
                    server.BreakWritesAfter = left - count;
                }
                WriteAt(buffer, offset, count);
            }
        }

        private void WriteAt(byte[] buffer, int offset, int count)
        {
            node.Content.Position = position;
            node.Content.Write(buffer, offset, count);
            node.Modified = DateTimeOffset.UtcNow;
            position += count;
        }

        public override void SetLength(long value)
        {
            lock (server._lock)
            {
                node.Content.SetLength(value);
            }
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin)
        {
            Assert.Equal(SeekOrigin.Begin, origin);
            return position = offset;
        }
    }
}
