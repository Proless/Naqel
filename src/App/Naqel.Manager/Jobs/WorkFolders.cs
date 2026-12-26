using System.Diagnostics;

namespace Naqel.Manager;

/// <summary>
/// The folders on this computer that jobs' engines write in before a file is whole, one for each job, named by its id
/// (<see cref="Naqel.Plugins.IJobFiles.WorkFolder"/>). The engines make them; the manager deletes them.
/// </summary>
/// <param name="root">The folder they're in, which holds nothing else</param>
internal sealed class WorkFolders(string root)
{
    /// <summary>The full path of a job's folder, whether or not it's there.</summary>
    public string Of(string jobId) => Path.Combine(root, jobId);

    /// <summary>
    /// Deletes a job's folder with all that's in it. One that can't be deleted stays until Naqel starts again, such as while a
    /// program that wrote in it hasn't quite exited.
    /// </summary>
    public void Delete(string jobId)
    {
        var folder = Of(jobId);
        try
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning($"The work folder {folder} couldn't be deleted: {ex.Message}");
        }
    }

    /// <summary>Deletes the folders of jobs that aren't there anymore.</summary>
    /// <param name="jobIds">The jobs there are</param>
    public void DeleteOthers(IReadOnlySet<string> jobIds)
    {
        if (!Directory.Exists(root))
        {
            return;
        }
        // Only what has the name of a job, should anything else have come in
        foreach (var name in Directory.GetDirectories(root).Select(Path.GetFileName).OfType<string>().Where(name => Guid.TryParseExact(name, "N", out _) && !jobIds.Contains(name)))
        {
            Delete(name);
        }
    }
}
