using System.Collections.Concurrent;
using System.Diagnostics;
using Naqel.Plugins;

namespace Naqel.Plugin.RealDebrid;

/// <summary>
/// Which files Real-Debrid handed out for which transfer, by their ids in the list of the account's downloads, so what's in that
/// list can be told to be in Naqel, also a torrent's file, whose link no transfer has. Kept in a file, a line for each, for as long
/// as the transfer is there.
/// </summary>
internal sealed class HandedOut : ITransferObserver
{
    private readonly string _path;
    private readonly Func<IReadOnlyList<TransferInfo>> _transfers;
    private readonly ConcurrentDictionary<(string Transfer, string File), bool> _files;
    private readonly Lock _writing = new();

    public HandedOut(string path, Func<IReadOnlyList<TransferInfo>> transfers)
    {
        _path = path;
        _transfers = transfers;
        _files = Load();
    }

    /// <summary>The ids of the files handed out for the transfers there are that go through Real-Debrid.</summary>
    public IReadOnlySet<string> Files
    {
        get
        {
            var transfers = TransferIds();
            return _files.Keys.Where(file => transfers.Contains(file.Transfer)).Select(file => file.File).ToHashSet(StringComparer.Ordinal);
        }
    }

    /// <summary>Takes in a file handed out for a transfer.</summary>
    public void Add(string transferId, ReadyFile file)
    {
        if (file.Id is { } id && _files.TryAdd((transferId, id), true))
        {
            Write(() => File.AppendAllText(_path, $"{transferId} {id}\n"));
        }
    }

    /// <inheritdoc />
    public Task OnEventAsync(TransferEvent transferEvent, CancellationToken cancellationToken)
    {
        if (transferEvent.Kind == TransferEventKind.Removed)
        {
            // All that went at once, so the events of the others find nothing left to do
            var transfers = TransferIds();
            var gone = _files.Keys.Where(file => !transfers.Contains(file.Transfer)).ToList();
            if (gone.Count > 0)
            {
                Write(() =>
                {
                    gone.ForEach(file => _files.TryRemove(file, out _));
                    WholeFile.Replace(_path, string.Concat(_files.Keys.Select(file => $"{file.Transfer} {file.File}\n")));
                });
            }
        }
        return Task.CompletedTask;
    }

    private HashSet<string> TransferIds() => _transfers().Select(transfer => transfer.Id).ToHashSet(StringComparer.Ordinal);

    // Without it, a file only shows as one that isn't in Naqel, which no transfer should fail for
    private void Write(Action write)
    {
        lock (_writing)
        {
            try
            {
                write();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Trace.TraceWarning($"Which files Real-Debrid handed out for which transfer can't be kept: {ex.Message}");
            }
        }
    }

    private ConcurrentDictionary<(string Transfer, string File), bool> Load()
    {
        try
        {
            return File.Exists(_path)
                ? new(File.ReadLines(_path).Select(line => line.Split(' ')).Where(parts => parts.Length == 2).DistinctBy(parts => (parts[0], parts[1])).Select(parts => KeyValuePair.Create((parts[0], parts[1]), true)))
                : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning($"Which files Real-Debrid handed out for which transfer can't be read: {ex.Message}");
            return [];
        }
    }
}
