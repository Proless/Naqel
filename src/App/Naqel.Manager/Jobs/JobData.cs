namespace Naqel.Manager;

/// <summary>
/// The keys of what the manager keeps in a job's data (<see cref="Plugins.JobInfo.Data"/>).
/// </summary>
public static class JobData
{
    /// <summary>The id of the plugin that added the job itself, rather than the user (<see cref="Plugins.IJobs"/>).</summary>
    public const string AddedBy = "addedBy";

    /// <summary>
    /// Kept as <c>true</c> with a job added without a destination while there were rules, which say where it goes
    /// (<see cref="IJobPlacement"/>), rather than the user for this one.
    /// </summary>
    public const string ByRules = "byRules";

    /// <summary>
    /// The folder a job was given of its own in its destination, such as one for all of a playlist's videos: also in the one
    /// the rules say (<see cref="IJobPlacement"/>), and deleted with the last of its jobs (<see cref="JobFolders"/>).
    /// </summary>
    public const string Folder = "folder";

    /// <summary>What a job is called until its files say (<see cref="Plugins.JobInfo.Title"/>).</summary>
    public const string Title = "title";

    /// <summary>Kept as <c>true</c> with a job that moves its files (<see cref="Plugins.JobInfo.Move"/>).</summary>
    public const string Move = "move";

    /// <summary>
    /// The names of the locations files of a completed job may have been moved to since, separated by commas, beside the one it
    /// saved to (<see cref="Plugins.SavedFile.LocationName"/>), so that it needn't be looked for in every job's files.
    /// </summary>
    public const string MovedTo = "movedTo";

    /// <summary>The ids of the jobs a finished job's files continued as, separated by commas, such as a torrent's.</summary>
    public const string ContinuedAs = "continuedAs";

    /// <summary>The id of the job whose finished file this job continues, such as the download of its torrent file.</summary>
    public const string ContinuedFrom = "continuedFrom";

    /// <summary>Why a finished file another engine takes couldn't be continued, a line for each.</summary>
    public const string FollowUpProblem = "followUpProblem";

    /// <summary>The locations a job's files may be in, beside the one it saved to (<see cref="MovedTo"/>).</summary>
    internal static IReadOnlyList<string> LocationsMovedTo(IReadOnlyDictionary<string, string> data) =>
        data.GetValueOrDefault(MovedTo)?.Split(',', StringSplitOptions.RemoveEmptyEntries) ?? [];

    /// <summary>A job's data with <paramref name="changes"/>, a <c>null</c> deleting what's kept.</summary>
    internal static Dictionary<string, string> With(IReadOnlyDictionary<string, string> data, IEnumerable<KeyValuePair<string, string?>> changes)
    {
        var updated = new Dictionary<string, string>(data, StringComparer.Ordinal);
        foreach (var (key, value) in changes)
        {
            if (value == null)
            {
                updated.Remove(key);
            }
            else
            {
                updated[key] = value;
            }
        }
        return updated;
    }
}
