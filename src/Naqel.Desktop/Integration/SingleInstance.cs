using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;

namespace Naqel.Desktop.Integration;

/// <summary>
/// One app per data folder. The first takes the folder's lock and listens on a channel only the same user can open;
/// a second start hands its links to the first over it and exits, as when the system opens a magnet link or a
/// torrent file with Naqel while it runs.
/// </summary>
internal sealed class SingleInstance : IDisposable
{
    // Every message starts with it, so a stray connection is ignored, and the protocol can change one day
    private const string Header = "naqel-links/1";
    private const int MaxLinks = 1_000;
    private const int MaxLineLength = 64 * 1024;

    private readonly DataLock _lock;
    private readonly string _pipeName;
    private readonly CancellationTokenSource _stopping = new();
    private readonly Lock _gate = new();
    private readonly List<IReadOnlyList<string>> _waiting = [];
    private Action<IReadOnlyList<string>>? _received;
    private Task? _listening;

    private SingleInstance(DataLock dataLock, string pipeName)
    {
        _lock = dataLock;
        _pipeName = pipeName;
    }

    /// <summary>
    /// Becomes the app for <paramref name="dataDirectory"/>, or returns <c>null</c> when another app is.
    /// </summary>
    public static SingleInstance? TryStart(string dataDirectory)
    {
        if (DataLock.TryTake(dataDirectory) is not { } dataLock)
        {
            return null;
        }
        var instance = new SingleInstance(dataLock, PipeNameOf(dataDirectory));
        instance._listening = Task.Run(instance.ListenAsync);
        return instance;
    }

    /// <summary>
    /// Hands <paramref name="links"/> to the app running on <paramref name="dataDirectory"/>, which shows its window;
    /// with no links, it only shows its window.
    /// </summary>
    /// <returns>Whether the running app took them</returns>
    public static async Task<bool> HandOverAsync(string dataDirectory, IReadOnlyList<string> links, TimeSpan timeout)
    {
        try
        {
            await using var pipe = new NamedPipeClientStream(".", PipeNameOf(dataDirectory), PipeDirection.Out, PipeOptions.CurrentUserOnly | PipeOptions.Asynchronous);
            using var cancel = new CancellationTokenSource(timeout);
            // The first app may still be starting; connecting waits for it to listen, up to the timeout
            await pipe.ConnectAsync(cancel.Token).ConfigureAwait(false);
            await using var writer = new StreamWriter(pipe, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            await writer.WriteLineAsync(Header).ConfigureAwait(false);
            foreach (var link in links.Take(MaxLinks))
            {
                await writer.WriteLineAsync(link.ReplaceLineEndings(" ")).ConfigureAwait(false);
            }
            await writer.FlushAsync(cancel.Token).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or OperationCanceledException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// Hears links handed over from now on; those that came before are handed to it at once.
    /// </summary>
    public void OnLinks(Action<IReadOnlyList<string>> received)
    {
        List<IReadOnlyList<string>> waiting;
        lock (_gate)
        {
            _received = received;
            waiting = [.. _waiting];
            _waiting.Clear();
        }
        foreach (var links in waiting)
        {
            received(links);
        }
    }

    public void Dispose()
    {
        _stopping.Cancel();
        try
        {
            _listening?.Wait(TimeSpan.FromSeconds(2));
        }
        catch (AggregateException)
        {
            // It stopped
        }
        _stopping.Dispose();
        _lock.Dispose();
    }

    // The same data folder gives the same name, however its path is written; a hash keeps it short and safe for the
    // system's pipe or socket names
    internal static string PipeNameOf(string dataDirectory)
    {
        var path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(dataDirectory));
        if (OperatingSystem.IsWindows())
        {
            path = path.ToUpperInvariant();
        }
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(path));
        return "naqel-" + Convert.ToHexStringLower(hash.AsSpan(0, 12));
    }

    // The next pipe is made as soon as a sender connects, before its pipe closes: on Linux a pipe is a socket, and
    // while none listens, a sender is refused or connects to one that's closing and loses its links
    private async Task ListenAsync()
    {
        var next = Listen();
        try
        {
            while (!_stopping.IsCancellationRequested)
            {
                var pipe = next;
                try
                {
                    await pipe.WaitForConnectionAsync(_stopping.Token).ConfigureAwait(false);
                    next = Listen();
                    var links = await ReadAsync(pipe, _stopping.Token).ConfigureAwait(false);
                    if (links != null)
                    {
                        Deliver(links);
                    }
                }
                catch (OperationCanceledException) when (_stopping.IsCancellationRequested)
                {
                    return;
                }
                catch (IOException)
                {
                    // A sender that went away halfway; the next one is listened for
                }
                finally
                {
                    await pipe.DisposeAsync().ConfigureAwait(false);
                }
                if (pipe == next)
                {
                    // It broke before a sender came
                    next = Listen();
                }
            }
        }
        finally
        {
            await next.DisposeAsync().ConfigureAwait(false);
        }
    }

    private NamedPipeServerStream Listen() =>
        new(_pipeName, PipeDirection.In, NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte, PipeOptions.CurrentUserOnly | PipeOptions.Asynchronous);

    // A message is the header, then a link per line; anything else is ignored
    private static async Task<List<string>?> ReadAsync(Stream pipe, CancellationToken cancellationToken)
    {
        using var reader = new StreamReader(pipe, Encoding.UTF8);
        if (await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false) != Header)
        {
            return null;
        }
        var links = new List<string>();
        while (links.Count < MaxLinks && await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false) is { } line)
        {
            if (line.Length is > 0 and <= MaxLineLength)
            {
                links.Add(line);
            }
        }
        return links;
    }

    private void Deliver(IReadOnlyList<string> links)
    {
        Action<IReadOnlyList<string>>? received;
        lock (_gate)
        {
            received = _received;
            if (received == null)
            {
                _waiting.Add(links);
            }
        }
        received?.Invoke(links);
    }
}
