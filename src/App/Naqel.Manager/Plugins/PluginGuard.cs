using System.Diagnostics;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Runtime.Loader;
using Naqel.Plugins;

namespace Naqel.Manager;

/// <summary>
/// Asks a plugin's code what has to be answered at once, such as whether it takes a link, without letting it harm the
/// others: when it throws or doesn't answer in time, the answer is the one that leaves it out, and what went wrong is
/// kept with the plugin (<see cref="LoadedPlugin.LastFault"/>) and traced. One that didn't answer isn't asked again
/// until it did (<see cref="LoadedPlugin.Unresponsive"/>), so it holds Naqel up once at most.
/// </summary>
public static class PluginGuard
{
    /// <summary>How long a plugin has to answer what it's asked at once; by far more than one that's well needs.</summary>
    internal static readonly TimeSpan AnswersWithin = TimeSpan.FromSeconds(10);

    // The same fault again is traced no more often than that, as every link is asked about again and again
    private static readonly TimeSpan BetweenTraces = TimeSpan.FromMinutes(1);

    private static bool _survivesCrashes;

    /// <summary>What <paramref name="ask"/> answers, or <paramref name="otherwise"/> when it throws.</summary>
    /// <param name="asked">Whose code it is: something a plugin made, or a delegate of it</param>
    /// <param name="doing">What it's asked, to say when it fails</param>
    /// <param name="ask">Asks it</param>
    /// <param name="otherwise">The answer that leaves it out</param>
    public static T Ask<T>(object asked, string doing, Func<T> ask, T otherwise)
    {
        var context = ContextOf(asked);
        if (context is { Unresponsive: true })
        {
            return otherwise;
        }
        try
        {
            return Within(context, ask);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Report(context, TypeOf(asked), doing, ex);
            return otherwise;
        }
    }

    /// <summary>
    /// Has a plugin do something at once that it may refuse, such as check a setting: what it throws is thrown, but no
    /// longer waited for than for an answer.
    /// </summary>
    /// <param name="asked">Whose code it is: something a plugin made, or a delegate of it</param>
    /// <param name="doing">What it does, to say when it doesn't end</param>
    /// <param name="run">Has it do it</param>
    /// <exception cref="TimeoutException">It didn't end in time, or didn't answer before and hasn't since</exception>
    public static T Run<T>(object asked, string doing, Func<T> run)
    {
        var context = ContextOf(asked);
        if (context is { Unresponsive: true })
        {
            throw new TimeoutException($"{context.PluginId} isn't responding");
        }
        try
        {
            return Within(context, run);
        }
        catch (TimeoutException ex) when (context is { Unresponsive: true })
        {
            Report(context, TypeOf(asked), doing, ex);
            throw;
        }
    }

    // Naqel's own code needs no thread to be left behind on
    private static T Within<T>(PluginLoadContext? context, Func<T> ask)
    {
        if (context == null)
        {
            return ask();
        }
        var left = new TaskCompletionSource();
        try
        {
            return PluginThread.Ask(ask, context.AnswersWithin, () =>
            {
                // Not before it's marked, however late "late" is
                left.Task.Wait();
                context.Unresponsive = false;
            });
        }
        catch (PluginThread.LeftBehindException ex)
        {
            context.Unresponsive = true;
            left.SetResult();
            throw new TimeoutException(ex.Message, ex);
        }
    }

    /// <summary>Whether a source resolver takes a link.</summary>
    public static bool Takes(this ISourceResolver resolver, Uri reference) => Ask(resolver, nameof(ISourceResolver.CanResolve), () => resolver.CanResolve(reference), otherwise: false);

    /// <summary>Whether a target resolver takes a destination.</summary>
    public static bool Takes(this ITargetResolver resolver, Uri destination) => Ask(resolver, nameof(ITargetResolver.CanResolve), () => resolver.CanResolve(destination), otherwise: false);

    /// <summary>Raises a plugin's event for each that follows it, so one that throws keeps none of the others from hearing.</summary>
    public static void Raise<T>(this Action<T>? handlers, string what, T value)
    {
        foreach (var handler in handlers?.GetInvocationList() ?? [])
        {
            Ask(handler, what, () =>
            {
                ((Action<T>)handler)(value);
                return true;
            }, otherwise: false);
        }
    }

    /// <summary>Raises an event of Naqel's that plugins follow, for each of them.</summary>
    public static void Raise(this Action? handlers, string what)
    {
        foreach (var handler in handlers?.GetInvocationList() ?? [])
        {
            Ask(handler, what, () =>
            {
                ((Action)handler)();
                return true;
            }, otherwise: false);
        }
    }

    /// <summary>
    /// Has Naqel go on when a plugin's code fails on a thread of its own, where nothing else could catch it and .NET would
    /// end the process. For the whole process, as it starts.
    /// </summary>
    /// <remarks>
    /// It's no help against a stack overflow, a crash in a native library or a lack of memory, which .NET ends the process
    /// for in any case.
    /// </remarks>
    public static void SurviveCrashes()
    {
        // .NET takes one handler and no second, and tests start a program in their process again and again
        if (Interlocked.Exchange(ref _survivesCrashes, true))
        {
            return;
        }
        ExceptionHandling.SetUnhandledExceptionHandler(exception =>
        {
            if (CrashedIn(exception) is not { } context)
            {
                return false;
            }
            Report(context, null, "a thread of its own", exception);
            return true;
        });
    }

    // The plugin whose thread it was: what .NET called first there. On a thread of Naqel's own something would be left undone
    private static PluginLoadContext? CrashedIn(Exception exception) =>
        new StackTrace(exception).GetFrames().Reverse()
            .Select(frame => frame.GetMethod()?.Module.Assembly)
            .FirstOrDefault(assembly => assembly != null && !PluginFit.IsNet(assembly.GetName().Name ?? "")) is { } first
            ? AssemblyLoadContext.GetLoadContext(first) as PluginLoadContext
            : null;

    private static Type TypeOf(object asked) => asked is Delegate { Method.DeclaringType: { } declaring } ? declaring : asked.GetType();

    private static PluginLoadContext? ContextOf(object asked) => AssemblyLoadContext.GetLoadContext(TypeOf(asked).Assembly) as PluginLoadContext;

    /// <summary>Keeps what a plugin's code threw with it, and traces it.</summary>
    public static void Report(object asked, string doing, Exception exception) => Report(ContextOf(asked), TypeOf(asked), doing, exception);

    private static void Report(PluginLoadContext? context, Type? type, string doing, Exception exception)
    {
        var before = context?.LastFault;
        var now = DateTimeOffset.UtcNow;
        if (before != null && before.Doing == doing && before.Reason == exception.Message && now - before.At < BetweenTraces)
        {
            return;
        }
        if (context != null)
        {
            context.LastFault = new PluginFault(now, doing, exception.Message);
        }
        Trace.TraceWarning($"{context?.PluginId ?? type?.FullName} failed ({doing}), which Naqel goes on without: {exception.Message}");
    }
}
