using Naqel.Plugins;

namespace Naqel.Manager;

/// <summary>
/// What a job waits in the queue with while another writes the file it's to replace. The UIs word it themselves, by its key.
/// </summary>
public static class FileInUse
{
    /// <summary>The message's key, whatever engine runs the job, as Naqel's own words have it.</summary>
    public const string Key = "naqel.jobs.fileInUse";

    /// <summary>Its English, with the file's <c>name</c>.</summary>
    public const string Template = "Another transfer is saving {name}. This transfer continues when the other one finishes.";

    /// <summary>The error of a job that waits for the file <paramref name="name"/>.</summary>
    internal static JobError ErrorFor(string name) => new(TransferErrorKind.AlreadyExists, Template.Replace("{name}", name, StringComparison.Ordinal), IsTransient: true)
    {
        Key = Key,
        Arguments = new Dictionary<string, string> { ["name"] = name }
    };

    /// <summary>Whether that's what <paramref name="error"/> says.</summary>
    internal static bool Is(JobError error) => error.Key == Key;
}

/// <summary>
/// Another job writes the file <paramref name="name"/>, which this one is to replace.
/// </summary>
#pragma warning disable CA1032 // Only thrown here, with the file's name
internal sealed class FileInUseException(string name) : TransferException(FileInUse.ErrorFor(name).Message, TransferErrorKind.AlreadyExists, isTransient: true, side: TransferSide.Target)
#pragma warning restore CA1032
{
    /// <summary>What the job waits with.</summary>
    public JobError Error { get; } = FileInUse.ErrorFor(name);
}
