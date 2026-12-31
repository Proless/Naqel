using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.Cryptography;
using Naqel.Contracts;
using Naqel.Files;
using Naqel.Manager;
using Naqel.Plugins;
using Naqel.Storage;

namespace Naqel.Application;

/// <summary>
/// The folder transfers work in where what they do needs one: which it is, by the user's settings, by how Naqel was
/// started, or <c>work</c> in Naqel's data folder, and whether it can be used. In any other than that one Naqel has a folder
/// of its own, so several can share it, and never makes the folder itself: where a share isn't mounted, nothing is written
/// below it. What's saved to a location on a disk of this computer is worked on in a folder of Naqel's own there instead.
/// </summary>
/// <param name="options">How Naqel was started</param>
/// <param name="data">Naqel's data folder</param>
/// <param name="settings">The user's settings, and where it's kept which folders there were</param>
/// <param name="mounts">Say whether what they're on is there</param>
internal sealed class AppWorkFolder(NaqelAppOptions options, string data, AppSettingsStore settings, FolderMounts mounts) : IAsyncDisposable
{
    /// <summary>The most bytes transfers have in the one in the data folder, unless told otherwise, as it's on the disk of Naqel's own data.</summary>
    public const long DefaultLimit = 10_000_000_000;

    // How long a folder has to answer, as a share whose server is off may never do
    private static readonly TimeSpan AnswersWithin = TimeSpan.FromSeconds(10);

    // How long it may still take once Naqel stops
    private static readonly TimeSpan StopsWithin = TimeSpan.FromSeconds(5);

    // Each folder as a storage, by its path, as the mounts know them again by that
    private readonly ConcurrentDictionary<string, FileStorage> _folders = new(StringComparer.Ordinal);
    private readonly string? _configured = options.WorkFolder is { } configured ? Checked(configured) : null;
    private string _instance = "";
    // The folders of Naqel's own in those the user named, that in use and those before it that transfers may have content in,
    // and in locations
    private volatile IReadOnlyList<string> _roots = [];
    // Held while they change, as transfers start while the user changes the settings
    private readonly SemaphoreSlim _keeping = new(1, 1);
    // What's being tried in a folder, which goes on by itself once nobody waits for it anymore
    private readonly ConcurrentDictionary<Task, bool> _trying = new();

    private string Default => Path.Combine(data, "work");

    /// <summary>Where the transfers' folders are now, and the most bytes they may have there together, if there's a limit.</summary>
    public (string Root, long? Limit) Current => (RootOf(FolderOf(settings.Current)), LimitOf(settings.Current));

    /// <summary>Whether transfers work there also where they could do without, if there's room.</summary>
    public bool IsPreferred => UseOf(settings.Current) == WorkFolderUse.WhenThereIsRoom;

    /// <summary>Where the transfers' folders were before.</summary>
    public IReadOnlyList<string> Formers => [.. _roots.Prepend(Default).Where(root => root != Current.Root)];

    /// <summary>Reads which folders there were, as Naqel starts, maybe with another than it had.</summary>
    public async Task LoadAsync(CancellationToken cancellationToken)
    {
        await mounts.LoadAsync(cancellationToken).ConfigureAwait(false);
        _instance = await settings.LoadInstanceAsync(cancellationToken).ConfigureAwait(false);
        _roots = await settings.LoadWorkFoldersAsync(cancellationToken).ConfigureAwait(false);
        await KeepAsync(Current.Root, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Forgets the folders of before that are gone, once the manager has looked what transfers have in them.</summary>
    public async Task ForgetFormersAsync(CancellationToken cancellationToken)
    {
        var gone = new List<string>();
        foreach (var root in _roots.Where(root => root != Current.Root))
        {
            var folder = NamedOf(root)!;
            // One that can't be reached now may have a transfer's content
            if (await mounts.MissingAsync(folder, StorageOf(folder), fresh: false, cancellationToken).ConfigureAwait(false) == null && !Directory.Exists(root))
            {
                gone.Add(root);
                await mounts.ForgetAsync(folder, cancellationToken).ConfigureAwait(false);
            }
        }
        if (gone.Count > 0)
        {
            await ChangeAsync(roots => [.. roots.Except(gone)], cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// The folder transfers work in that save to a location's folder: one in it, where it's on a disk of this computer, so
    /// what they made is only renamed. Over a network that would take longer than working here, so <c>null</c> then.
    /// </summary>
    public async Task<string?> WithinAsync(string folder, CancellationToken cancellationToken)
    {
        var root = RootOf(folder);
        // The folder of a location is only made with the first thing saved there
        if (root == Current.Root || !await mounts.IsOnDiskAsync(folder, StorageOf(folder), cancellationToken).ConfigureAwait(false) || !Directory.Exists(folder))
        {
            return null;
        }
        await KeepAsync(root, cancellationToken).ConfigureAwait(false);
        return root;
    }

    /// <summary>
    /// Forgets what a location's folder was on, as the user goes on with it without that, or it's gone; the work folder itself
    /// is asked about for its own sake.
    /// </summary>
    public Task ForgetMountAsync(IStorage location, CancellationToken cancellationToken) =>
        location is FileStorage { Root: var folder } && folder != FolderOf(settings.Current) ? mounts.ForgetAsync(folder, cancellationToken) : Task.CompletedTask;

    /// <summary>Has transfers work where the settings say now.</summary>
    public async Task ApplyAsync(TransferManager manager, CancellationToken cancellationToken)
    {
        var (root, limit) = Current;
        await KeepAsync(root, cancellationToken).ConfigureAwait(false);
        await manager.SetWorkFolderAsync(root, limit, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Why the transfers' folders can't be used where they are, or <c>null</c> where they can: what the folder is on isn't there, or
    /// it isn't itself.
    /// </summary>
    public async Task<TransferError?> MissingAsync(string root, bool fresh, CancellationToken cancellationToken)
    {
        if (NamedOf(root) is not { } folder)
        {
            return null;
        }
        if (await mounts.MissingAsync(folder, StorageOf(folder), fresh, cancellationToken).ConfigureAwait(false) is { } missing)
        {
            return TransferErrorOf(ErrorFor(missing, folder));
        }
        return Directory.Exists(folder) ? null : TransferErrorOf(ErrorMessages.Create(NaqelErrorCode.InvalidState, "workFolder.notFound", ("path", folder)));
    }

    /// <summary>What's known of the folder in use.</summary>
    public async Task<WorkFolderInfo> DescribeAsync(TransferManager manager, CancellationToken cancellationToken)
    {
        var now = settings.Current;
        var folder = FolderOf(now);
        var started = new NaqelSettings();
        var info = new WorkFolderInfo(folder, now.WorkFolder != null ? WorkFolderSource.Settings : _configured != null ? WorkFolderSource.Configuration : WorkFolderSource.Default)
        {
            Limit = LimitOf(now),
            StartedWith = FolderOf(started),
            LimitStartedWith = LimitOf(started),
            Use = UseOf(now),
            UseStartedWith = UseOf(started)
        };
        if (await MissingAsync(Current.Root, fresh: true, cancellationToken).ConfigureAwait(false) is { } problem)
        {
            return info with { Problem = problem };
        }
        try
        {
            return await Task.Run(async () =>
            {
                var details = await StorageOf(folder).GetDetailsAsync(CancellationToken.None).ConfigureAwait(false);
                return info with { Used = manager.MeasureWorkFolder(), Backend = details.Backend, BackendType = details.BackendType, Available = details.Available, Total = details.Total };
            }, CancellationToken.None).WaitAsync(AnswersWithin, cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            return info with { Problem = TransferErrorOf(ErrorFor(new MissingStorage(folder, Silent: true), folder)) };
        }
    }

    /// <summary>
    /// Tries whether transfers can work in a folder: writes a file there, reads it back, renames and deletes it.
    /// </summary>
    /// <returns>What holds it, and how much room it has</returns>
    /// <exception cref="NaqelException">They can't</exception>
    public async Task<LocationDetails> TestAsync(string path, CancellationToken cancellationToken)
    {
        var folder = Checked(path);
        // Of one transfers are or were in it's known what it was on, so it isn't taken for what's on the disk below that
        if (_roots.Contains(RootOf(folder)) && await mounts.MissingAsync(folder, StorageOf(folder), fresh: true, cancellationToken).ConfigureAwait(false) is { } missing)
        {
            throw ErrorFor(missing, folder);
        }
        try
        {
            var start = new Task<Task<LocationDetails>>(async () =>
            {
                Try(folder);
                var details = await StorageOf(folder).GetDetailsAsync(CancellationToken.None).ConfigureAwait(false);
                return new LocationDetails { Path = folder, Backend = details.Backend, BackendType = details.BackendType, Available = details.Available, Total = details.Total };
            });
            var trying = start.Unwrap();
            // Before it starts, so whoever disposes of this meanwhile waits for it
            _trying[trying] = true;
            _ = trying.ContinueWith(done => _trying.TryRemove(done, out _), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            start.Start(TaskScheduler.Default);
            return await trying.WaitAsync(AnswersWithin, cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            throw ErrorMessages.Create(NaqelErrorCode.Failed, "workFolder.testTimedOut", ("path", folder), ("seconds", (int)AnswersWithin.TotalSeconds));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw ErrorMessages.Create(NaqelErrorCode.Failed, "workFolder.failed", ex, ("path", folder), ("reason", ex.Message));
        }
    }

    /// <summary>Goes on with a folder without what it was on, which won't be back: what it's on now is what it's on from here on.</summary>
    public async Task<LocationDetails> UseWithoutMountAsync(string path, CancellationToken cancellationToken)
    {
        await mounts.ForgetAsync(Checked(path), cancellationToken).ConfigureAwait(false);
        return await TestAsync(path, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Says in the log why transfers can't work in the folder Naqel was started with, if they can't.</summary>
    public async Task CheckAsync(CancellationToken cancellationToken)
    {
        var folder = FolderOf(settings.Current);
        try
        {
            if (await MissingAsync(Current.Root, fresh: true, cancellationToken).ConfigureAwait(false) is { } problem)
            {
                Trace.TraceWarning($"{problem.Message}. Transfers that need it wait until it's there.");
            }
            else if (folder != Default)
            {
                await TestAsync(folder, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (NaqelException ex)
        {
            Trace.TraceWarning(ex.Message);
        }
        catch (OperationCanceledException)
        {
            // Naqel stops
        }
    }

    /// <summary>A folder as it's kept: its full path, without a separator at its end.</summary>
    /// <exception cref="NaqelException">It isn't a full path</exception>
    public static string Checked(string path) =>
        path is { Length: > 0 } && Path.IsPathFullyQualified(path) && path.IndexOfAny(Path.GetInvalidPathChars()) < 0
            ? Path.TrimEndingDirectorySeparator(Path.GetFullPath(path))
            : throw Errors.Invalid("workFolder.notAPath", ("path", path));

    private string FolderOf(NaqelSettings now) => now.WorkFolder ?? _configured ?? Default;

    // Another folder than the one Naqel was started with has a limit only if the user gives it one
    private long? LimitOf(NaqelSettings now) =>
        (now.WorkFolderLimit ?? (now.WorkFolder == null ? options.WorkFolderLimit : null) ?? (FolderOf(now) == Default ? DefaultLimit : 0)) is > 0 and var limit ? limit : null;

    private WorkFolderUse UseOf(NaqelSettings now) => now.WorkFolderUse ?? options.WorkFolderUse;

    private string RootOf(string folder) => folder == Default ? folder : Path.Combine(folder, StorageLocations.WorkFolder, _instance);

    /// <summary>
    /// Waits for what's still being tried in a folder, so nothing is written there once Naqel stopped, but no longer than a
    /// share that's there takes.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        try
        {
            await Task.WhenAll(_trying.Keys).WaitAsync(StopsWithin).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or UnauthorizedAccessException)
        {
            // A share that doesn't answer keeps Naqel from stopping no longer; why a folder can't be used was said already
        }
        _keeping.Dispose();
    }

    // The folder the user named, or a location's, that one of Naqel's own is in, or null for the one in the data folder
    private string? NamedOf(string root) => root == Default ? null : Path.GetDirectoryName(Path.GetDirectoryName(root));

    private FileStorage StorageOf(string folder) => _folders.GetOrAdd(folder, static folder => new FileStorage(folder));

    // Before anything is written there, so it's found again whenever Naqel ends. The one in the data folder always is.
    private async Task KeepAsync(string root, CancellationToken cancellationToken)
    {
        if (root != Default && !_roots.Contains(root))
        {
            await ChangeAsync(roots => roots.Contains(root) ? roots : [.. roots, root], cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task ChangeAsync(Func<IReadOnlyList<string>, IReadOnlyList<string>> change, CancellationToken cancellationToken)
    {
        await _keeping.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var roots = change(_roots);
            await settings.SaveWorkFoldersAsync(roots, cancellationToken).ConfigureAwait(false);
            _roots = roots;
        }
        finally
        {
            _keeping.Release();
        }
    }

    private void Try(string folder)
    {
        // The one in the data folder is Naqel's to make
        if (folder != Default && !Directory.Exists(folder))
        {
            throw Errors.Invalid("workFolder.notFound", ("path", folder));
        }
        var root = RootOf(folder);
        Directory.CreateDirectory(root);
        var file = Path.Combine(root, $"test-{Guid.NewGuid():N}");
        var renamed = file + ".renamed";
        try
        {
            var content = RandomNumberGenerator.GetBytes(4096);
            using (var stream = new FileStream(file, FileMode.CreateNew, FileAccess.Write))
            {
                stream.Write(content);
                stream.Flush(flushToDisk: true);
            }
            File.Move(file, renamed);
            if (!File.ReadAllBytes(renamed).AsSpan().SequenceEqual(content))
            {
                throw new IOException("What was written isn't what was read back");
            }
            File.Delete(renamed);
        }
        finally
        {
            DeleteUnused(file, renamed, root);
        }
    }

    // What a test leaves, and the folders made for it, but for those transfers may be about to work in
    private void DeleteUnused(string file, string renamed, string root)
    {
        try
        {
            File.Delete(file);
            File.Delete(renamed);
            if (root != Default && !_roots.Contains(root))
            {
                Directory.Delete(root);
                Directory.Delete(Path.GetDirectoryName(root)!);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Another Naqel's is there too, or what made the test fail has this fail as well
        }
    }

    private static NaqelException ErrorFor(MissingStorage missing, string folder) =>
        ErrorMessages.Create(NaqelErrorCode.InvalidState, missing.Silent ? "workFolder.silent" : "workFolder.missing", ("backend", missing.Backend), ("path", folder));

    // What a transfer that needs the folder waits with, which the UIs word themselves, whatever engine runs the transfer
    private static TransferError TransferErrorOf(NaqelException error) =>
        new(TransferErrorKind.Network, error.Message, IsTransient: true) { Key = $"naqel.{error.Key}", Arguments = error.Arguments.ToDictionary(StringComparer.Ordinal) };
}
