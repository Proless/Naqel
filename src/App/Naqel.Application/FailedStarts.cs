using System.Globalization;

namespace Naqel.Application;

/// <summary>
/// How often in a row Naqel didn't get through its start, by a number kept in the data folder from a start's beginning
/// until a minute after it, or until Naqel stops in order: what's still there had it end otherwise. A plugin can end the
/// process in ways nothing in it can prevent, so after two such starts Naqel does without those that aren't its own.
/// </summary>
internal sealed class FailedStarts(string dataDirectory, TimeProvider time) : IDisposable
{
    public const string FileName = "starting";

    private const int TooMany = 2;
    private static readonly TimeSpan GotThrough = TimeSpan.FromMinutes(1);

    private readonly string _file = Path.Combine(dataDirectory, FileName);
    private ITimer? _timer;

    /// <summary>Notes that Naqel starts.</summary>
    /// <returns>Whether too many starts right before this one failed</returns>
    public bool Begin()
    {
        try
        {
            var failed = File.Exists(_file) && int.TryParse(File.ReadAllText(_file), NumberStyles.None, CultureInfo.InvariantCulture, out var before) ? before : 0;
            File.WriteAllText(_file, (failed + 1).ToString(CultureInfo.InvariantCulture));
            return failed >= TooMany;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Uncounted, then
            return false;
        }
    }

    /// <summary>Notes that Naqel started: if it still runs in a minute, it got through.</summary>
    public void Started() => _timer = time.CreateTimer(_ => Forget(), null, GotThrough, Timeout.InfiniteTimeSpan);

    /// <summary>Notes that Naqel stops in order, which it got through too if it had started.</summary>
    public void Dispose()
    {
        if (_timer != null)
        {
            _timer.Dispose();
            Forget();
        }
    }

    private void Forget()
    {
        try
        {
            File.Delete(_file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Counted once too often, at worst
        }
    }
}
