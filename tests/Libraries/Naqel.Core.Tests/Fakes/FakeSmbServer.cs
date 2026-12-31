extern alias smb;

using smb::Naqel.Smb;

namespace Naqel.Core.Tests.Fakes;

/// <summary>
/// A share on an SMB server in memory, below <see cref="SmbStorage"/>'s connections: folders and files whose names match
/// whatever their case, a user with a password, and connections that can break. As the real one must never be asked two
/// things at once, one that is fails the test's transfer for good.
/// </summary>
public sealed class FakeSmbServer
{
    private readonly object _lock = new();
    private readonly Dictionary<string, Node> _nodes = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<Connection> _connections = [];

    /// <summary>The room on its disk, or <c>null</c> for a server that can't say.</summary>
    public (long Available, long Total)? Space { get; set; } = (5_000, 8_000);

    /// <summary>The folders it was asked how much room there is in.</summary>
    public List<string> SpaceAsked { get; } = [];

    /// <summary>How many connections were opened.</summary>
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

    /// <summary>The files open now.</summary>
    public int OpenFiles { get; private set; }

    /// <summary>Breaks the connection the next writes come over, after this many bytes.</summary>
    public long? BreakWritesAfter { get; set; }

    /// <summary>Makes the next rename the last that comes over its connection: it's done, but its answer is lost.</summary>
    public bool LosesRenameAnswer { get; set; }

    /// <summary>Runs after each write, with how many there were, such as to break something then.</summary>
    public Action<int>? AfterWrite { get; set; }

    private int _writes;

    /// <summary>Whether it copies when asked to; one that doesn't refuses.</summary>
    public bool Copies { get; set; } = true;

    /// <summary>The most bytes it copies in one request.</summary>
    public int MostCopied { get; set; } = 100_000;

    /// <summary>Runs after each copy it made, with how many bytes it copied so far, such as to break something then.</summary>
    public Action<long>? AfterCopy { get; set; }

    /// <summary>How many bytes it copied.</summary>
    public long Copied { get; private set; }

    /// <summary>The shares a file to copy was opened in.</summary>
    public List<string> SharesCopiedFrom { get; } = [];

    /// <summary>Whether it flushes a file when asked to; one that doesn't refuses.</summary>
    public bool Flushes { get; set; } = true;

    /// <summary>How many times it was asked to flush a file.</summary>
    public int FlushesAsked { get; private set; }

    /// <summary>The connect function <see cref="SmbStorage"/> takes.</summary>
    internal async Task<ISmbConnection> ConnectAsync(SmbOptions options, CancellationToken cancellationToken)
    {
        await Task.Yield();
        cancellationToken.ThrowIfCancellationRequested();
        if (options.User != "me" || options.Password != "secret")
        {
            throw new TransferException("The server refused the user name or password", TransferErrorKind.Unauthorized);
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
            _connections.ForEach(connection => connection.Dispose());
        }
    }

    /// <summary>
    /// Restarts the server after its power failed: every connection breaks, and what wasn't flushed is gone, while the files
    /// keep their names and lengths, as they can on a real one.
    /// </summary>
    /// <param name="noticed">Whether the connections know it at once, and not only with the next request.</param>
    public void LosePower(bool noticed = true)
    {
        lock (_lock)
        {
            _connections.ForEach(connection => connection.Break(noticed));
            foreach (var node in _nodes.Values.Where(node => node.Content != null))
            {
                var left = new byte[node.Content!.Length];
                node.Flushed.AsSpan(0, Math.Min(left.Length, node.Flushed.Length)).CopyTo(left);
                node.Content = left;
            }
        }
    }

    public void AddFile(string path, byte[] content)
    {
        lock (_lock)
        {
            AddFolders(Parent(path));
            _nodes[path] = new Node(path, content);
        }
    }

    /// <summary>A folder that only leads to <paramref name="target"/>, as a junction does.</summary>
    public void AddLink(string path, string target)
    {
        lock (_lock)
        {
            _nodes[path] = new Node(path, null) { Target = target };
        }
    }

    public byte[]? FileAt(string path)
    {
        lock (_lock)
        {
            return _nodes.TryGetValue(path, out var node) ? node.Content?.ToArray() : null;
        }
    }

    /// <summary>Every path in the share, in order.</summary>
    public List<string> Paths()
    {
        lock (_lock)
        {
            return [.. _nodes.Values.Select(node => node.Path).OrderBy(path => path, StringComparer.Ordinal)];
        }
    }

    private void AddFolders(string path)
    {
        if (path.Length > 0 && !_nodes.ContainsKey(path))
        {
            AddFolders(Parent(path));
            _nodes[path] = new Node(path, null);
        }
    }

    private static string Parent(string path) => path.LastIndexOf('/') is var slash && slash < 0 ? "" : path.Substring(0, slash);

    private sealed class Node(string path, byte[]? content)
    {
        public string Path { get; set; } = path;

        public byte[]? Content { get; set; } = content;

        /// <summary>What's on the disk.</summary>
        public byte[] Flushed { get; set; } = content ?? [];

        public string? Target { get; init; }

        public DateTimeOffset Modified { get; set; } = DateTimeOffset.UtcNow;

        public SmbEntry Entry => new(Path.Substring(Path.LastIndexOf('/') + 1), Content == null, Content?.Length ?? 0, Modified, Target != null);
    }

    private sealed class Connection(FakeSmbServer server) : ISmbConnection
    {
        private int _asking;
        private bool _broken;

        public bool IsConnected { get; private set; } = true;

        public Task<SmbEntry?> GetAsync(string path, CancellationToken cancellationToken) =>
            Ask(() => path.Length == 0 ? new SmbEntry("", true, 0, default) : server._nodes.TryGetValue(path, out var node) ? node.Entry : null, cancellationToken);

        public Task<IReadOnlyList<SmbEntry>> ListAsync(string path, CancellationToken cancellationToken) => Ask(() =>
        {
            Folder(path);
            var from = server._nodes.TryGetValue(path, out var node) && node.Target != null ? node.Target : path;
            return (IReadOnlyList<SmbEntry>)[.. server._nodes.Values.Where(each => string.Equals(Parent(each.Path), from, StringComparison.OrdinalIgnoreCase)).Select(each => each.Entry)];
        }, cancellationToken);

        public Task<ISmbFile> OpenAsync(string path, SmbOpenMode mode, CancellationToken cancellationToken) => Ask(() =>
        {
            CheckName(path);
            if (mode == SmbOpenMode.Create)
            {
                Folder(Parent(path));
                if (server._nodes.ContainsKey(path))
                {
                    throw new TransferException($"There's something at '{path}' already", TransferErrorKind.AlreadyExists);
                }
                server._nodes[path] = new Node(path, []);
            }
            if (!server._nodes.TryGetValue(path, out var node) || node.Content == null)
            {
                throw NotThere(path);
            }
            server.OpenFiles++;
            return (ISmbFile)new OpenFile(server, this, node);
        }, cancellationToken);

        public Task<ISmbFile> OpenInShareAsync(string share, string path, CancellationToken cancellationToken)
        {
            server.SharesCopiedFrom.Add(share);
            return OpenAsync(path, SmbOpenMode.Read, cancellationToken);
        }

        public Task<(long Available, long Total)?> GetSpaceAsync(string path, CancellationToken cancellationToken) => Ask(() =>
        {
            Folder(path);
            server.SpaceAsked.Add(path);
            return server.Space;
        }, cancellationToken);

        public Task CreateFolderAsync(string path, CancellationToken cancellationToken) => Ask(() =>
        {
            CheckName(path);
            Folder(Parent(path));
            server.AddFolders(path);
            return true;
        }, cancellationToken);

        public Task DeleteAsync(string path, SmbEntry entry, CancellationToken cancellationToken) => Ask(() =>
        {
            if (!server._nodes.TryGetValue(path, out var node))
            {
                throw NotThere(path);
            }
            if (node.Target == null && server._nodes.Keys.Any(key => string.Equals(Parent(key), path, StringComparison.OrdinalIgnoreCase)))
            {
                throw new TransferException($"The server refused it ({path}): the folder isn't empty", TransferErrorKind.Protocol);
            }
            return server._nodes.Remove(path);
        }, cancellationToken);

        // As Samba does: it looks whether the name is free and then renames, and another connection can come between
        public async Task RenameAsync(string from, string to, bool replace, CancellationToken cancellationToken)
        {
            await Ask(() =>
            {
                CheckName(to);
                if (!server._nodes.ContainsKey(from))
                {
                    throw NotThere(from);
                }
                if (server._nodes.ContainsKey(to) && !replace)
                {
                    throw new TransferException($"There's something at '{to}' already", TransferErrorKind.AlreadyExists);
                }
                if (server._nodes.TryGetValue(to, out var there) && there.Content == null)
                {
                    throw new TransferException($"The server doesn't allow this on '{to}'", TransferErrorKind.AccessDenied);
                }
                return true;
            }, cancellationToken);
            await Ask(() => Rename(from, to), cancellationToken);
        }

        private bool Rename(string from, string to)
        {
            foreach (var node in server._nodes.Values.Where(node => (node.Path + "/").StartsWith(from + "/", StringComparison.OrdinalIgnoreCase)).ToList())
            {
                server._nodes.Remove(node.Path);
                node.Path = to + node.Path.Substring(from.Length);
                server._nodes[node.Path] = node;
            }
            if (server.LosesRenameAnswer)
            {
                server.LosesRenameAnswer = false;
                Dispose();
                throw new TransferException("The connection to the server failed", TransferErrorKind.Network, isTransient: true);
            }
            return true;
        }

        public void Dispose() => IsConnected = false;

        public void Break(bool noticed) => (_broken, IsConnected) = (true, IsConnected && !noticed);

        private void Folder(string path)
        {
            if (path.Length > 0 && (!server._nodes.TryGetValue(path, out var node) || node.Content != null))
            {
                throw NotThere(path);
            }
        }

        private static void CheckName(string path)
        {
            if (path.IndexOfAny(['\\', ':', '*', '?', '"', '<', '>', '|']) >= 0)
            {
                throw new TransferException($"The server doesn't accept the name '{path}'", TransferErrorKind.Unsupported);
            }
        }

        private static TransferException NotThere(string path) => new($"'{path}' not found", TransferErrorKind.NotFound);

        // Answers a moment later, so that requests made at once meet
        public async Task<T> Ask<T>(Func<T> answer, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (Interlocked.Increment(ref _asking) > 1)
            {
                throw new TransferException("Two requests at once on one connection", TransferErrorKind.Integrity);
            }
            try
            {
                await Task.Yield();
                lock (server._lock)
                {
                    IsConnected &= !_broken;
                    return IsConnected ? answer() : throw new TransferException("The connection to the server failed", TransferErrorKind.Network, isTransient: true);
                }
            }
            finally
            {
                Interlocked.Decrement(ref _asking);
            }
        }
    }

    private sealed class OpenFile(FakeSmbServer server, Connection connection, Node node) : ISmbFile
    {
        private Node Node => node;

        private Connection Connection => connection;

        public Task<int> CopyAsync(ISmbFile from, long offset, int count, CancellationToken cancellationToken) => connection.Ask(() =>
        {
            var source = (OpenFile)from;
            Assert.Same(connection, source.Connection);
            if (!server.Copies)
            {
                return 0;
            }
            var bytes = source.Node.Content!.Skip((int)offset).Take(Math.Min(count, server.MostCopied)).ToArray();
            var whole = node.Content!;
            Array.Resize(ref whole, (int)Math.Max(whole.Length, offset + bytes.Length));
            bytes.CopyTo(whole, (int)offset);
            node.Content = whole;
            server.Copied += bytes.Length;
            server.AfterCopy?.Invoke(server.Copied);
            return bytes.Length;
        }, cancellationToken);

        public Task<byte[]> ReadAsync(long offset, int count, CancellationToken cancellationToken) =>
            connection.Ask(() => node.Content!.Skip((int)offset).Take(count).ToArray(), cancellationToken);

        public Task WriteAsync(long offset, ReadOnlyMemory<byte> content, CancellationToken cancellationToken) => connection.Ask(() =>
        {
            var bytes = content.ToArray();
            var breaks = server.BreakWritesAfter < bytes.Length;
            if (breaks)
            {
                Array.Resize(ref bytes, (int)server.BreakWritesAfter!.Value);
            }
            var whole = node.Content!;
            Array.Resize(ref whole, (int)Math.Max(whole.Length, offset + bytes.Length));
            bytes.CopyTo(whole, (int)offset);
            node.Content = whole;
            node.Modified = DateTimeOffset.UtcNow;
            server.BreakWritesAfter = breaks ? null : server.BreakWritesAfter - bytes.Length;
            if (breaks)
            {
                connection.Dispose();
                throw new TransferException("The connection to the server failed", TransferErrorKind.Network, isTransient: true);
            }
            server.AfterWrite?.Invoke(++server._writes);
            return true;
        }, cancellationToken);

        public Task<bool> FlushAsync(CancellationToken cancellationToken) => connection.Ask(() =>
        {
            server.FlushesAsked++;
            if (server.Flushes)
            {
                node.Flushed = [.. node.Content!];
            }
            return server.Flushes;
        }, cancellationToken);

        public Task<long> GetLengthAsync(CancellationToken cancellationToken) => connection.Ask(() => (long)node.Content!.Length, cancellationToken);

        public Task SetLengthAsync(long length, CancellationToken cancellationToken) => connection.Ask(() =>
        {
            var whole = node.Content!;
            Array.Resize(ref whole, (int)length);
            node.Content = whole;
            return true;
        }, cancellationToken);

        public Task SetModifiedAsync(DateTimeOffset modified, CancellationToken cancellationToken) => connection.Ask(() =>
        {
            node.Modified = modified;
            return true;
        }, cancellationToken);

        public Task CloseAsync()
        {
            lock (server._lock)
            {
                server.OpenFiles--;
            }
            return Task.CompletedTask;
        }
    }
}
