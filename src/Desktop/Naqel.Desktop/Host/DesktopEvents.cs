using Naqel.Contracts;
using Naqel.Plugins;
using Naqel.Desktop.Localization;

namespace Naqel.Desktop.Host;

/// <summary>
/// What the app does with a Naqel itself while the web UI shows it: this computer's, or a server's through
/// <c>Naqel.Client</c>. It tells the user through the system when a download finishes or fails, or a plugin
/// asks something, and pauses or resumes everything from the tray. The web UI tells the user itself while they look at
/// it, so <paramref name="notify"/> decides whether the system is needed. A lost connection to a server is tried again,
/// waiting longer each time.
/// </summary>
/// <param name="naqel">This computer's Naqel, or a server's</param>
/// <param name="notify">Tells the user, with a title and a message</param>
/// <param name="source">A server's name, which its notifications start with; <c>null</c> for this computer</param>
/// <param name="owned">What goes with this, such as a server's client</param>
internal sealed class DesktopEvents(INaqel naqel, Action<string, string> notify, string? source = null, IAsyncDisposable? owned = null) : IAsyncDisposable
{
    private static readonly TimeSpan[] Retries = [TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(15), TimeSpan.FromMinutes(1)];

    private readonly CancellationTokenSource _stopping = new();
    private Task _following = Task.CompletedTask;

    /// <summary>The Naqel followed.</summary>
    public INaqel Naqel => naqel;

    /// <summary>How long to wait before trying a lost connection again, the first time; the tests make it short.</summary>
    public TimeSpan FirstRetry { get; init; } = Retries[0];

    /// <summary>Told of the Naqel's settings when they change, such as the language and light or dark.</summary>
    public Action<NaqelSettings>? OnSettings { get; init; }

    /// <summary>Starts following Naqel's events, from now on.</summary>
    public void Start() => _following = FollowAsync();

    /// <summary>Pauses every download that can be.</summary>
    public async Task PauseAllAsync()
    {
        foreach (var job in await naqel.Jobs.ListAsync(_stopping.Token).ConfigureAwait(false))
        {
            if (job.State is not (JobState.Paused or JobState.Completed or JobState.Seeding or JobState.Failed or JobState.Finishing))
            {
                await naqel.Jobs.PauseAsync(job.Id, _stopping.Token).ConfigureAwait(false);
            }
        }
    }

    /// <summary>Resumes every paused download.</summary>
    public async Task ResumeAllAsync()
    {
        foreach (var job in await naqel.Jobs.ListAsync(_stopping.Token).ConfigureAwait(false))
        {
            if (job.State == JobState.Paused)
            {
                await naqel.Jobs.ResumeAsync(job.Id, _stopping.Token).ConfigureAwait(false);
            }
        }
    }

    /// <summary>What the user is told of an event, if anything.</summary>
    public static (string Title, string Message)? NotificationOf(NaqelEvent @event) => @event switch
    {
        JobChanged { Kind: JobEventKind.Completed } changed => (Localizer.Format("notifications.completed"), changed.Job.Title ?? NameOf(changed.Job.Reference)),
        JobChanged { Kind: JobEventKind.Failed } changed => (Localizer.Format("notifications.failed"),
            Localizer.Format("notifications.failedWhy", ("name", changed.Job.Title ?? NameOf(changed.Job.Reference)), ("problem", changed.Job.Error?.Message ?? ""))),
        PromptOpened opened => (Localizer.Format("notifications.prompt"), opened.Prompt.Request.Title),
        _ => null
    };

    /// <summary>A job's name: the last part of its link's path, or its host.</summary>
    public static string NameOf(Uri reference)
    {
        if (!reference.IsAbsoluteUri)
        {
            return reference.OriginalString;
        }
        var path = Uri.UnescapeDataString(reference.AbsolutePath.TrimEnd('/'));
        var name = path[(path.LastIndexOf('/') + 1)..];
        return name.Length > 0 ? name : reference.Host.Length > 0 ? reference.Host : reference.OriginalString;
    }

    public async ValueTask DisposeAsync()
    {
        await _stopping.CancelAsync().ConfigureAwait(false);
        try
        {
            await _following.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Stopped
        }
        _stopping.Dispose();
        if (owned != null)
        {
            await owned.DisposeAsync().ConfigureAwait(false);
        }
    }

    // Following again after falling behind, as what was missed only matters to the page, which lists everything anew;
    // and after a lost connection, waiting longer each time. A key that no longer works ends it: the window says so
    private async Task FollowAsync()
    {
        var failures = 0;
        while (!_stopping.IsCancellationRequested)
        {
            try
            {
                await foreach (var @event in naqel.SubscribeAsync(_stopping.Token).ConfigureAwait(false))
                {
                    failures = 0;
                    if (@event is SettingsChanged settings)
                    {
                        OnSettings?.Invoke(settings.Settings);
                    }
                    if (NotificationOf(@event) is { } notification)
                    {
                        notify(source == null ? notification.Title : Localizer.Format("notifications.from", ("server", source), ("title", notification.Title)), notification.Message);
                    }
                }
                return;
            }
            catch (NaqelException ex) when (ex.Code == NaqelErrorCode.FellBehind)
            {
                // Subscribe again
            }
            catch (NaqelException ex) when (ex.Code != NaqelErrorCode.Unauthorized)
            {
                var wait = failures == 0 ? FirstRetry : Retries[Math.Min(failures, Retries.Length - 1)];
                failures++;
                try
                {
                    await Task.Delay(wait, _stopping.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }
            catch (NaqelException)
            {
                return;
            }
            catch (OperationCanceledException) when (_stopping.IsCancellationRequested)
            {
                return;
            }
        }
    }
}
