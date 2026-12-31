using Naqel.Plugins;

namespace Naqel.Manager;

/// <summary>
/// What a transfer waits in the queue with while another writes the file it's to replace. The UIs word it themselves, by its key.
/// </summary>
public static class FileInUse
{
    /// <summary>The message's key, whatever engine runs the transfer, as Naqel's own words have it.</summary>
    public const string Key = "naqel.transfers.fileInUse";

    /// <summary>Its English, with the file's <c>name</c>.</summary>
    public const string Template = "Another transfer is saving {name}. This transfer continues when the other one finishes.";

    /// <summary>The error of a transfer that waits for the file <paramref name="name"/>.</summary>
    internal static TransferError ErrorFor(string name) => new(TransferErrorKind.AlreadyExists, Template.Replace("{name}", name, StringComparison.Ordinal), IsTransient: true)
    {
        Key = Key,
        Arguments = new Dictionary<string, string> { ["name"] = name }
    };

    /// <summary>Whether that's what <paramref name="error"/> says.</summary>
    internal static bool Is(TransferError error) => error.Key == Key;
}

/// <summary>
/// Another transfer writes the file <paramref name="name"/>, which this one is to replace.
/// </summary>
#pragma warning disable CA1032 // Only thrown here, with the file's name
internal sealed class FileInUseException(string name) : TransferErrorException(FileInUse.ErrorFor(name), TransferSide.Target);
#pragma warning restore CA1032
