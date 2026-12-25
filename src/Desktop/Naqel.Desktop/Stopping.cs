using System.Diagnostics;

namespace Naqel.Desktop;

/// <summary>
/// Stops what the app holds before it ends, however that goes: whoever quits Naqel wants it gone, and mustn't be left with
/// one that runs on without a window.
/// </summary>
internal static class Stopping
{
    /// <summary>How long all of it may take: time to save where the transfers are, but not to seem stuck.</summary>
    public static TimeSpan Patience { get; } = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Runs <paramref name="stops"/> one after another. One that fails is passed over, as is one that takes longer than its
    /// share of the time that's left, so the ones after it have theirs.
    /// </summary>
    /// <param name="patience">How long all of them may take</param>
    /// <param name="stops">What stops each thing, in order</param>
    public static async Task AllAsync(TimeSpan patience, params IReadOnlyList<Func<ValueTask>> stops)
    {
        var watch = Stopwatch.StartNew();
        for (var i = 0; i < stops.Count; i++)
        {
            var stop = stops[i];
            var left = patience - watch.Elapsed;
            try
            {
                // Off this thread, as one could also block it
                await Task.Run(async () => await stop().ConfigureAwait(false)).WaitAsync(left > TimeSpan.Zero ? left / (stops.Count - i) : TimeSpan.Zero).ConfigureAwait(false);
            }
#pragma warning disable CA1031 // The app ends whatever it was
            catch (Exception ex)
#pragma warning restore CA1031
            {
                Trace.TraceWarning($"Something didn't stop as Naqel quit: {ex.Message}");
            }
        }
    }
}
