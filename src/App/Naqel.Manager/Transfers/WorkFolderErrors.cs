using System.Globalization;
using Naqel.Plugins;

namespace Naqel.Manager;

/// <summary>
/// What transfers say when there isn't room for them in the work folder. The UIs word it themselves, by its key, and its sizes,
/// which are in bytes, as they do others.
/// </summary>
public static class WorkFolderErrors
{
    /// <summary>The key of the message of a transfer that waits for room, whatever engine runs it, as Naqel's own words have it.</summary>
    public const string FullKey = "naqel.workFolder.full";

    /// <summary>Its English, with how much the transfer <c>needed</c> and how much was <c>available</c>.</summary>
    public const string Full = "Waiting for space in the work folder: {needed} needed, {available} available";

    /// <summary>The key of the message of a transfer that needs more than there can ever be.</summary>
    public const string TooLargeKey = "naqel.workFolder.tooLarge";

    /// <summary>Its English, with how much the transfer <c>needed</c> and how much there can be at <c>most</c>.</summary>
    public const string TooLarge = "Not enough space in the work folder: {needed} needed, {most} at most";

    // How many bytes the transfer needed
    internal const string NeededArgument = "needed";

    private static readonly string[] Units = ["B", "KB", "MB", "GB", "TB"];

    internal static TransferError FullFor(long needed, long available) => ErrorFor(FullKey, Full, isTransient: true, (NeededArgument, needed), ("available", available));

    internal static TransferError TooLargeFor(long needed, long most) => ErrorFor(TooLargeKey, TooLarge, isTransient: false, (NeededArgument, needed), ("most", most));

    internal static TransferError ErrorFor(string key, string template, bool isTransient, params (string Name, long Bytes)[] sizes) =>
        new(TransferErrorKind.InsufficientStorage, sizes.Aggregate(template, (text, size) => text.Replace($"{{{size.Name}}}", TextOf(size.Bytes), StringComparison.Ordinal)), isTransient)
        {
            Key = key,
            Arguments = sizes.ToDictionary(size => size.Name, size => size.Bytes.ToString(CultureInfo.InvariantCulture), StringComparer.Ordinal)
        };

    // As the web UI writes sizes in English
    private static string TextOf(long bytes)
    {
        var (value, unit) = ((double)bytes, 0);
        for (; value >= 1000 && unit < Units.Length - 1; unit++)
        {
            value /= 1000;
        }
        return $"{value.ToString(value < 100 && unit > 0 ? "0.#" : "0", CultureInfo.InvariantCulture)} {Units[unit]}";
    }
}
