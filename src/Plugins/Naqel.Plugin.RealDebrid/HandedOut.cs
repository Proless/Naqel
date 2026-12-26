using System.Collections.Concurrent;
using System.Diagnostics;
using Naqel.Plugins;

namespace Naqel.Plugin.RealDebrid;

/// <summary>
/// Which files Real-Debrid handed out for which job, by their ids in the list of the account's downloads, so what's in that
/// list can be told to be in Naqel, also a torrent's file, whose link no job has. Kept in a file, a line for each, for as long
/// as the job is there.
/// </summary>
internal sealed class HandedOut : IJobObserver
{
    private readonly string _path;
    private readonly Func<IReadOnlyList<JobInfo>> _jobs;
    private readonly ConcurrentDictionary<(string Job, string File), bool> _files;
    private readonly Lock _writing = new();

    public HandedOut(string path, Func<IReadOnlyList<JobInfo>> jobs)
    {
        _path = path;
        _jobs = jobs;
        _files = Load();
    }

    /// <summary>The ids of the files handed out for the jobs there are that go through Real-Debrid.</summary>
    public IReadOnlySet<string> Files
    {
        get
        {
            var jobs = JobIds();
            return _files.Keys.Where(file => jobs.Contains(file.Job)).Select(file => file.File).ToHashSet(StringComparer.Ordinal);
        }
    }

    /// <summary>Takes in a file handed out for a job.</summary>
    public void Add(string jobId, ReadyFile file)
    {
        if (file.Id is { } id && _files.TryAdd((jobId, id), true))
        {
            Write(() => File.AppendAllText(_path, $"{jobId} {id}\n"));
        }
    }

    /// <inheritdoc />
    public Task OnEventAsync(JobEvent jobEvent, CancellationToken cancellationToken)
    {
        if (jobEvent.Kind == JobEventKind.Removed)
        {
            // All that went at once, so the events of the others find nothing left to do
            var jobs = JobIds();
            var gone = _files.Keys.Where(file => !jobs.Contains(file.Job)).ToList();
            if (gone.Count > 0)
            {
                Write(() =>
                {
                    gone.ForEach(file => _files.TryRemove(file, out _));
                    // Replaced as a whole, so it's never half written
                    File.WriteAllLines(_path + ".new", _files.Keys.Select(file => $"{file.Job} {file.File}"));
                    File.Move(_path + ".new", _path, overwrite: true);
                });
            }
        }
        return Task.CompletedTask;
    }

    private HashSet<string> JobIds() => _jobs().Select(job => job.Id).ToHashSet(StringComparer.Ordinal);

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

    private ConcurrentDictionary<(string Job, string File), bool> Load()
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
