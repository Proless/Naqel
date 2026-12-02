using Naqel.Contracts;
using Naqel.Plugins;

namespace Naqel.Desktop.Host;

/// <summary>
/// What the app does with Naqel itself while the web UI shows it: tells the user through the system when a download
/// finishes or fails, or a plugin asks something, and pauses or resumes everything from the tray. The web UI tells the
/// user itself while they look at it, so <paramref name="notify"/> decides whether the system is needed.
/// </summary>
/// <param name="naqel">Naqel, as the app runs it</param>
/// <param name="notify">Tells the user, with a title and a message</param>
internal sealed class DesktopEvents(INaqel naqel, Action<string, string> notify) : IAsyncDisposable
{
    private readonly CancellationTokenSource _stopping = new();
    private Task _following = Task.CompletedTask;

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
        JobChanged { Kind: JobEventKind.Completed } changed => ("Download complete", NameOf(changed.Job.Reference)),
        JobChanged { Kind: JobEventKind.Failed } changed => ("Download failed", $"{NameOf(changed.Job.Reference)}: {changed.Job.Error?.Message}"),
        InteractionAsked asked => ("Naqel needs an answer", asked.Interaction.Request.Title),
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
    }

    // Following again after falling behind, as what was missed only matters to the page, which lists everything anew
    private async Task FollowAsync()
    {
        while (!_stopping.IsCancellationRequested)
        {
            try
            {
                await foreach (var @event in naqel.SubscribeAsync(_stopping.Token).ConfigureAwait(false))
                {
                    if (NotificationOf(@event) is { } notification)
                    {
                        notify(notification.Title, notification.Message);
                    }
                }
                return;
            }
            catch (NaqelException ex) when (ex.Code == NaqelErrorCode.FellBehind)
            {
                // Subscribe again
            }
            catch (OperationCanceledException) when (_stopping.IsCancellationRequested)
            {
                return;
            }
        }
    }
}
