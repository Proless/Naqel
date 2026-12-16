using System.Diagnostics;
using Microsoft.Extensions.Logging;

namespace Naqel.Server.Tests;

/// <summary>
/// The app's warnings and errors, which it traces, reach the server's log; the rest of what's traced doesn't.
/// </summary>
public sealed class TraceToLogTests
{
    [Fact]
    public void Warnings_and_errors_are_logged_and_nothing_else()
    {
        var logger = new RecordingLogger();
        using var listener = new TraceToLog(logger);
        var source = new TraceSource("Naqel.Tests", SourceLevels.All);
        source.Listeners.Clear();
        source.Listeners.Add(listener);

        source.TraceEvent(TraceEventType.Warning, 0, "A plugin's observer failed");
        source.TraceEvent(TraceEventType.Error, 0, "Something broke: {0}", 42);
        source.TraceEvent(TraceEventType.Information, 0, "Only information");
        source.TraceInformation("Also information");
        listener.WriteLine("A line");

        Assert.Equal([(LogLevel.Warning, "A plugin's observer failed"), (LogLevel.Error, "Something broke: 42")], logger.Entries);
    }

    private sealed class RecordingLogger : ILogger
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Entries.Add((logLevel, formatter(state, exception)));
    }
}
