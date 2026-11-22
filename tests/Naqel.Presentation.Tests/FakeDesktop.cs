using System.Collections.Concurrent;

namespace Naqel.Presentation.Tests;

/// <summary>
/// A desktop for the view models: a UI thread of its own, where everything they do runs as it would in the app, and
/// pickers, a browser and notifications that only record what was asked of them.
/// </summary>
internal sealed class FakeDesktop : IDesktopServices, IDisposable
{
    private readonly BlockingCollection<Action> _queue = [];
    private readonly Thread _thread;
    private readonly Lock _lock = new();
    private readonly List<(string Title, string Message)> _notified = [];

    public FakeDesktop()
    {
        _thread = new Thread(() =>
        {
            SynchronizationContext.SetSynchronizationContext(new UiContext(this));
            foreach (var action in _queue.GetConsumingEnumerable())
            {
                action();
            }
        })
        { IsBackground = true, Name = "UI" };
        _thread.Start();
    }

    /// <summary>What the folder picker picks next, or <c>null</c> for none.</summary>
    public string? FolderToPick { get; set; }

    public List<Uri> Opened { get; } = [];

    public IReadOnlyList<(string Title, string Message)> Notified
    {
        get
        {
            lock (_lock)
            {
                return [.. _notified];
            }
        }
    }

    public void Post(Action action) => _queue.Add(action);

    /// <summary>
    /// Runs <paramref name="test"/> on the UI thread, as a click would, and waits for it.
    /// </summary>
    public Task RunAsync(Func<Task> test)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Post(async () =>
        {
            try
            {
                await test();
                done.TrySetResult();
            }
            catch (Exception ex)
            {
                done.TrySetException(ex);
            }
        });
        return done.Task;
    }

    public Task<string?> PickFolderAsync(string title) => Task.FromResult(FolderToPick);

    public Task OpenUrlAsync(Uri url)
    {
        Opened.Add(url);
        return Task.CompletedTask;
    }

    public void Notify(string title, string message)
    {
        lock (_lock)
        {
            _notified.Add((title, message));
        }
    }

    public void Dispose()
    {
        _queue.CompleteAdding();
        _thread.Join();
        _queue.Dispose();
    }

    private sealed class UiContext(FakeDesktop desktop) : SynchronizationContext
    {
        public override void Post(SendOrPostCallback d, object? state) => desktop.Post(() => d(state));

        public override SynchronizationContext CreateCopy() => this;
    }
}

internal static class Eventually
{
    // Waits on the UI thread, so what it checks changes between its looks, not while it looks
    public static async Task Async(Func<bool> condition, string because)
    {
        var token = TestContext.Current.CancellationToken;
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
            {
                Assert.Fail($"Timed out waiting until {because}");
            }
            await Task.Delay(5, token);
        }
    }
}
