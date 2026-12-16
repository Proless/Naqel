using System.Diagnostics;

namespace Naqel.Server;

/// <summary>
/// The app's warnings and errors, which it traces, as the server's log, while Naqel runs: such as a plugin's observer
/// that failed, or a plugin that came with Naqel and couldn't be installed. The rest of what's traced stays out.
/// </summary>
internal sealed partial class TraceToLog(ILogger logger) : TraceListener
{
    public override void TraceEvent(TraceEventCache? eventCache, string source, TraceEventType eventType, int id, string? message)
    {
        switch (eventType)
        {
            case TraceEventType.Warning:
                Warning(logger, message ?? "");
                break;
            case TraceEventType.Error or TraceEventType.Critical:
                Error(logger, message ?? "");
                break;
        }
    }

    public override void TraceEvent(TraceEventCache? eventCache, string source, TraceEventType eventType, int id, string? format, params object?[]? args) =>
        TraceEvent(eventCache, source, eventType, id, args is { Length: > 0 } && format != null ? string.Format(System.Globalization.CultureInfo.InvariantCulture, format, args) : format);

    public override void Write(string? message)
    {
    }

    public override void WriteLine(string? message)
    {
    }

    [LoggerMessage(LogLevel.Warning, "{Message}")]
    private static partial void Warning(ILogger logger, string message);

    [LoggerMessage(LogLevel.Error, "{Message}")]
    private static partial void Error(ILogger logger, string message);
}
