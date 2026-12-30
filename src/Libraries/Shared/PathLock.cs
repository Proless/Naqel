using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Naqel.Storage;

/// <summary>
/// Has one at a time give a file its name in a storage, among all in this process. Some servers, such as Samba and Apache,
/// look whether a name is free and then rename, in two steps, so two files that take the same name in one moment would
/// both get it, and the later one replace the other; and Windows refuses to replace a file that's still open.
/// </summary>
/// <remarks>
/// Others that write to the storage, such as another computer, aren't kept out: between them, it's up to the server or the system. Whoever
/// has a path needs whatever it takes to finish already, such as a connection of a few, or two could wait for each other.
/// </remarks>
internal static class PathLock
{
    // One case for all: that two names a server tells apart wait for each other does no harm
    private static readonly Dictionary<string, Entry> Held = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Waits until no one else has <paramref name="path"/>, and has it until what's returned is disposed.
    /// </summary>
    /// <param name="root">The storage's folder with its server, such as <c>https://nas.local/dav/films/</c>, so that two storages
    /// that lead to the same file wait for each other</param>
    /// <param name="path">The file's path in the storage</param>
    /// <param name="cancellationToken">Stops waiting</param>
    public static async Task<IDisposable> AcquireAsync(string root, string path, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(path);
        var key = root.TrimEnd('/') + "/" + path;
        Entry? entry;
        lock (Held)
        {
            if (!Held.TryGetValue(key, out entry))
            {
                Held[key] = entry = new Entry();
            }
            entry.Users++;
        }
        try
        {
            await entry.Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            Leave(key, entry);
            throw;
        }
        return new Holder(key, entry);
    }

    private static void Leave(string key, Entry entry)
    {
        lock (Held)
        {
            if (--entry.Users == 0)
            {
                Held.Remove(key);
                entry.Gate.Dispose();
            }
        }
    }

    private sealed class Entry
    {
        public SemaphoreSlim Gate { get; } = new(1, 1);

        // Those that have it or wait for it
        public int Users { get; set; }
    }

    private sealed class Holder(string key, Entry entry) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                entry.Gate.Release();
                Leave(key, entry);
            }
        }
    }
}
