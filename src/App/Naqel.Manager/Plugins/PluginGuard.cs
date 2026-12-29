using System.Diagnostics;
using System.Runtime.Loader;
using Naqel.Plugins;

namespace Naqel.Manager;

/// <summary>
/// Asks a plugin's code what has to be answered at once, such as whether it takes a link, without letting it harm the
/// others: when it throws, the answer is the one that leaves it out, and what it threw is kept with the plugin
/// (<see cref="LoadedPlugin.LastFault"/>) and traced.
/// </summary>
public static class PluginGuard
{
    // The same fault again is traced no more often than that, as every link is asked about again and again
    private static readonly TimeSpan BetweenTraces = TimeSpan.FromMinutes(1);

    /// <summary>What <paramref name="ask"/> answers, or <paramref name="otherwise"/> when it throws.</summary>
    /// <param name="asked">Whose code it is: something a plugin made, or a delegate of it</param>
    /// <param name="doing">What it's asked, to say when it fails</param>
    /// <param name="ask">Asks it</param>
    /// <param name="otherwise">The answer that leaves it out</param>
    public static T Ask<T>(object asked, string doing, Func<T> ask, T otherwise)
    {
        try
        {
            return ask();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Report(asked, doing, ex);
            return otherwise;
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

    /// <summary>Keeps what a plugin's code threw with it, and traces it.</summary>
    public static void Report(object asked, string doing, Exception exception)
    {
        var type = asked is Delegate { Method.DeclaringType: { } declaring } ? declaring : asked.GetType();
        var context = AssemblyLoadContext.GetLoadContext(type.Assembly) as PluginLoadContext;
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
        Trace.TraceWarning($"{context?.PluginId ?? type.FullName} failed ({doing}), which Naqel goes on without: {exception.Message}");
    }
}
