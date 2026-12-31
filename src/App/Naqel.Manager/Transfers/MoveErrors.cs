using Naqel.Plugins;

namespace Naqel.Manager;

/// <summary>
/// What transfers that move files say when they can't. The UIs word it themselves, by its key.
/// </summary>
public static class MoveErrors
{
    // How many of the other transfers a message names
    private const int Few = 3;

    /// <summary>The key of the message of a transfer whose files others still use, whatever engine runs those, as Naqel's own words have it.</summary>
    public const string InUseKey = "naqel.move.inUse";

    /// <summary>Its English, with the file's or folder's <c>name</c> and the first few <c>transfers</c>.</summary>
    public const string InUse = "{name} is used by other transfers that aren't completed: {transfers}. Wait until they finish, or remove them, then try again.";

    /// <summary>The key of the message of a transfer one of whose files was changed again and again while it was moved.</summary>
    public const string ChangedKey = "naqel.move.changed";

    /// <summary>Its English, with the file's <c>name</c>.</summary>
    public const string Changed = "{name} was changed while it was being moved. The original wasn't deleted.";

    internal static TransferError InUseFor(string name, IReadOnlyList<TransferInfo> transfers) => ErrorFor(InUseKey, InUse, TransferErrorKind.AccessDenied,
        ("name", name), ("transfers", string.Join(", ", transfers.Take(Few).Select(NameOf)) + (transfers.Count > Few ? ", …" : "")));

    internal static TransferError ChangedFor(string name) => ErrorFor(ChangedKey, Changed, TransferErrorKind.SourceChanged, ("name", name));

    private static TransferError ErrorFor(string key, string template, TransferErrorKind kind, params (string Name, string Value)[] arguments) =>
        new(kind, arguments.Aggregate(template, (text, argument) => text.Replace($"{{{argument.Name}}}", argument.Value, StringComparison.Ordinal)), IsTransient: false)
        {
            Key = key,
            Arguments = arguments.ToDictionary(argument => argument.Name, argument => argument.Value)
        };

    private static string NameOf(TransferInfo transfer) => transfer.Title ?? (transfer.Progress.Files is [var only] ? only.Name : transfer.Reference.ToString());
}
