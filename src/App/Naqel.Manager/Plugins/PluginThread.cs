using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;

namespace Naqel.Manager;

/// <summary>
/// A thread that asks plugins what has to be answered at once, so whoever asks can go on without one that doesn't
/// answer: code can't be stopped from outside, only left behind on its thread. Threads are used again, as every link
/// is asked about again and again.
/// </summary>
internal sealed class PluginThread
{
    private static readonly ConcurrentBag<PluginThread> Idle = [];

    private readonly object _asked = new();
    private Call? _call;

    private PluginThread() => new Thread(Run) { IsBackground = true, Name = "Naqel plugin" }.Start();

    /// <summary>
    /// Runs <paramref name="ask"/>, and waits for it no longer than <paramref name="within"/>.
    /// </summary>
    /// <param name="ask">What to run</param>
    /// <param name="within">How long to wait for it</param>
    /// <param name="late">Called once it ends after all, when it took longer</param>
    /// <returns>What it returns; whatever it throws is thrown</returns>
    /// <exception cref="LeftBehindException">It took longer, and goes on by itself</exception>
    public static T Ask<T>(Func<T> ask, TimeSpan within, Action late)
    {
        T? result = default;
        var call = new Call(() => result = ask(), late, ExecutionContext.Capture());
        if (!Idle.TryTake(out var thread))
        {
            thread = new PluginThread();
        }
        lock (thread._asked)
        {
            thread._call = call;
            Monitor.Pulse(thread._asked);
        }
        call.WaitFor(within);
        return result!;
    }

    private void Run()
    {
        while (AnswerNext())
        {
        }
    }

    // Whether the thread stays for the next. All of a question is in here, so nothing on the waiting thread's stack keeps
    // a plugin in memory that answered
    [MethodImpl(MethodImplOptions.NoInlining)]
    private bool AnswerNext()
    {
        Call call;
        lock (_asked)
        {
            while (_call == null)
            {
                Monitor.Wait(_asked);
            }
            call = _call;
            _call = null;
        }
        call.Run();
        // Before whoever asked goes on, who may ask again
        var stays = Idle.Count < Environment.ProcessorCount;
        if (stays)
        {
            Idle.Add(this);
        }
        call.End();
        return stays;
    }

    // Not a TimeoutException, which what's asked may throw itself
#pragma warning disable CA1032 // Thrown and caught here alone
    internal sealed class LeftBehindException(string message) : Exception(message);
#pragma warning restore CA1032

    private sealed class Call(Action run, Action late, ExecutionContext? context)
    {
        private const int Ended = 1;
        private const int LeftBehind = 2;

        private readonly TaskCompletionSource _ended = new();
        private ExceptionDispatchInfo? _failure;
        private int _state;

        public void Run()
        {
            try
            {
                if (context == null)
                {
                    run();
                }
                else
                {
                    ExecutionContext.Run(context, _ => run(), null);
                }
            }
#pragma warning disable CA1031 // Whoever asked gets it, whatever it is
            catch (Exception ex)
#pragma warning restore CA1031
            {
                _failure = ExceptionDispatchInfo.Capture(ex);
            }
        }

        public void End()
        {
            if (Interlocked.CompareExchange(ref _state, Ended, 0) == LeftBehind)
            {
                late();
            }
            else
            {
                _ended.SetResult();
            }
        }

        public void WaitFor(TimeSpan within)
        {
            if (!_ended.Task.Wait(within) && Interlocked.CompareExchange(ref _state, LeftBehind, 0) == 0)
            {
                throw new LeftBehindException(string.Create(CultureInfo.InvariantCulture, $"It didn't answer within {within.TotalSeconds:0.#} seconds"));
            }
            _failure?.Throw();
        }
    }
}
