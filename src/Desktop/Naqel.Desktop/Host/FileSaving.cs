using Naqel.Contracts;
using Naqel.Desktop.Localization;
using Naqel.Files;
using Naqel.Manager;
using Naqel.Storage;

namespace Naqel.Desktop.Host;

/// <summary>A file or folder of a server to save on this computer.</summary>
/// <param name="Source">Its link, as <see cref="Connections.ServerFiles"/> reads it</param>
/// <param name="Folder">The folder's name, which what's in it is saved under; empty for a file</param>
internal sealed record SavedItem(Uri Source, string Folder);

/// <summary>Saves files and folders of a server in a folder of this computer.</summary>
internal interface IFileSaver
{
    /// <summary>Starts saving them in <paramref name="destination"/>; why each can't be, or <c>null</c> for one that's on its way, in their order.</summary>
    Task<IReadOnlyList<NaqelError?>> SaveAsync(IReadOnlyList<SavedItem> items, Uri destination);
}

/// <summary>Saves them as transfers of this computer's Naqel, which go on after a restart.</summary>
internal sealed class TransferSaver(ITransferOperations transfers) : IFileSaver
{
    public async Task<IReadOnlyList<NaqelError?>> SaveAsync(IReadOnlyList<SavedItem> items, Uri destination)
    {
        var added = await transfers.AddManyAsync([.. items.Select(item => new AddTransferRequest(item.Source)
        {
            Destination = destination,
            Folder = item.Folder,
            Resolver = NaqelEngine.EngineName
        })]).ConfigureAwait(true);
        return [.. added.Select(each => each.Error)];
    }
}

/// <summary>
/// Saves them by itself, where this computer has no Naqel: one after another for as long as the app runs, each file tried again when
/// the connection is lost and kept beside one that's there already. The user is told once each is saved, or why it isn't.
/// </summary>
/// <param name="files">Reads the servers' files</param>
/// <param name="notify">Tells the user, with a title and a message</param>
/// <param name="options">How they're transferred; the tests don't wait between tries</param>
internal sealed class DirectSaver(ISourceResolver files, Action<string, string> notify, TransferOptions? options = null) : IFileSaver, IAsyncDisposable
{
    private readonly TransferClient _client = new((options ?? TransferOptions.Default) with { DiscardPartialOnFailure = true });
    private readonly CancellationTokenSource _stopping = new();
    private readonly Lock _lock = new();
    private readonly HashSet<Task> _running = [];

    /// <summary>Whether any is still being saved.</summary>
    public bool IsSaving
    {
        get
        {
            lock (_lock)
            {
                return _running.Count > 0;
            }
        }
    }

    public Task<IReadOnlyList<NaqelError?>> SaveAsync(IReadOnlyList<SavedItem> items, Uri destination)
    {
        ArgumentNullException.ThrowIfNull(items);
        lock (_lock)
        {
            var run = Task.Run(() => SaveAllAsync(items, destination, _stopping.Token), CancellationToken.None);
            _running.Add(run);
            _ = run.ContinueWith(ended =>
            {
                lock (_lock)
                {
                    _running.Remove(ended);
                }
            }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }
        return Task.FromResult<IReadOnlyList<NaqelError?>>(new NaqelError?[items.Count]);
    }

    /// <summary>Stops saving; nothing is left of a file that isn't whole.</summary>
    public async ValueTask DisposeAsync()
    {
        await _stopping.CancelAsync().ConfigureAwait(false);
        Task[] running;
        lock (_lock)
        {
            running = [.. _running];
        }
        await Task.WhenAll(running).ConfigureAwait(false);
        _stopping.Dispose();
    }

    private async Task SaveAllAsync(IReadOnlyList<SavedItem> items, Uri destination, CancellationToken token)
    {
        foreach (var item in items)
        {
            var name = DesktopEvents.NameOf(item.Source);
            (string Name, string Problem)? failed;
            try
            {
                failed = await SaveAsync(item, destination, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex) when (ex is TransferException or IOException or UnauthorizedAccessException or OperationCanceledException)
            {
                failed = (name, ex.Message);
            }
            if (failed is { } why)
            {
                notify(Localizer.Format("notifications.failed"), Localizer.Format("notifications.failedWhy", ("name", why.Name), ("problem", why.Problem)));
            }
            else
            {
                notify(Localizer.Format("notifications.completed"), name);
            }
        }
    }

    // The first file that couldn't be saved, which doesn't keep the others from it
    private async Task<(string Name, string Problem)?> SaveAsync(SavedItem item, Uri destination, CancellationToken token)
    {
        // Makes the names safe, and keeps them inside the folder
        var folder = new FileStorage(destination.LocalPath);
        (string, string)? failed = null;
        if (item.Folder.Length > 0)
        {
            await MakeAsync(folder, item.Folder, token).ConfigureAwait(false);
        }
        await foreach (var resolved in Resolve.ItemsAsync(item.Source, [files], cancellationToken: token).ConfigureAwait(false))
        {
            var path = RelativePath.Combine(item.Folder, resolved.Path);
            if (resolved is not ResolvedSource source)
            {
                await MakeAsync(folder, path, token).ConfigureAwait(false);
                continue;
            }
            // A file by itself has its name from its link
            path = path.Length > 0 ? path : DesktopEvents.NameOf(item.Source);
            try
            {
                await _client.From(source.Source).To(folder.OpenWrite(path, WriteMode.KeepBoth, source.Info)).RunAsync(cancellationToken: token).ConfigureAwait(false);
            }
            catch (TransferException ex)
            {
                failed ??= (path, ex.Message);
            }
        }
        return failed;
    }

    // A folder, also one with nothing in it; what goes into one that's there already is beside what it has
    private static async Task MakeAsync(FileStorage folder, string path, CancellationToken token)
    {
        try
        {
            await folder.CreateFolderAsync(path, token).ConfigureAwait(false);
        }
        catch (TransferException ex) when (ex.Kind == TransferErrorKind.AlreadyExists)
        {
            // Where it's a file, what goes into it says so
        }
    }
}
