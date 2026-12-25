using Naqel.Contracts;
using Naqel.Files;
using Naqel.Manager;
using Naqel.Plugins;

namespace Naqel.Application;

/// <summary>
/// The files stored from the user's own device to add jobs for (<see cref="IJobOperations.StoreFileAsync"/>): each in a folder of
/// its own in Naqel's data, and with a link as if it were in a storage location, so engines and resolvers read it as any
/// other; that location is in no list, and nothing is saved there.
/// </summary>
/// <param name="directory">Where they're stored</param>
/// <param name="manager">Has the jobs, once Naqel started</param>
/// <param name="time">The clock</param>
internal sealed class StoredFiles(string directory, Func<JobManager> manager, TimeProvider time) : IJobObserver
{
    /// <summary>The name in their links, which no storage location can have.</summary>
    public const string Location = "from-your-device";

    /// <summary>The most bytes one may have.</summary>
    public const int MostBytes = 20_000_000;

    private static readonly TimeSpan WithoutJob = TimeSpan.FromDays(1);

    /// <summary>Makes them readable by their links.</summary>
    public void Start(StorageLocations locations)
    {
        Directory.CreateDirectory(directory);
        locations.Add(Location, new FileStorage(directory));
    }

    /// <summary>Deletes those older than a day that no job is for.</summary>
    public void Sweep()
    {
        var used = manager().Jobs.Select(job => FolderOf(job.Reference)).OfType<string>().ToHashSet(StringComparer.Ordinal);
        foreach (var folder in new DirectoryInfo(directory).EnumerateDirectories())
        {
            if (!used.Contains(folder.Name) && time.GetUtcNow() - folder.CreationTimeUtc > WithoutJob)
            {
                Delete(folder.Name);
            }
        }
    }

    public async Task<StoredFile> StoreAsync(string name, Stream content, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(content);
        if (name.Length > 200 || !RelativePath.IsValid(name) || name.IndexOfAny(['/', '\\', ':']) >= 0)
        {
            throw Errors.Invalid("jobs.fileName", ("name", name));
        }
        var folder = Guid.NewGuid().ToString("N")[..12];
        var link = StorageLocations.UriOf(Location, $"{folder}/{name}", folder: false);
        // Naqel's own would only copy it
        if (!manager().Resolvers.All.Any(resolver => resolver.Name != NaqelEngine.EngineName && resolver.CanHandle(link)))
        {
            throw ErrorMessages.Create(NaqelErrorCode.UnsupportedLink, "jobs.fileNotTaken", ("name", name));
        }
        Sweep();
        Directory.CreateDirectory(Path.Combine(directory, folder));
        try
        {
            var file = new FileStream(Path.Combine(directory, folder, name), FileMode.CreateNew);
            await using (file.ConfigureAwait(false))
            {
                var buffer = new byte[81_920];
                for (int read, all = 0; (read = await content.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0;)
                {
                    if ((all += read) > MostBytes)
                    {
                        throw Errors.Invalid("jobs.fileTooBig", ("name", name), ("most", MostBytes / 1_000_000));
                    }
                    await file.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                }
            }
        }
        catch
        {
            Delete(folder);
            throw;
        }
        return new StoredFile(link);
    }

    /// <inheritdoc />
    public Task OnEventAsync(JobEvent jobEvent, CancellationToken cancellationToken)
    {
        if (jobEvent.Kind == JobEventKind.Removed && FolderOf(jobEvent.Job.Reference) is { } folder && !manager().Jobs.Any(job => FolderOf(job.Reference) == folder))
        {
            Delete(folder);
        }
        return Task.CompletedTask;
    }

    // The folder of a stored file's link, or null for any other link
    private static string? FolderOf(Uri link) =>
        link is { IsAbsoluteUri: true, Scheme: StorageLocations.Scheme, Host: Location, Segments: [_, var folder, _] } ? folder.TrimEnd('/') : null;

    private void Delete(string folder)
    {
        try
        {
            Directory.Delete(Path.Combine(directory, folder), recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Gone already, or tried again with the next
        }
    }
}
