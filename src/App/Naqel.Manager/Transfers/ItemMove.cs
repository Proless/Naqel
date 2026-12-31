using Naqel.Plugins;

namespace Naqel.Manager;

/// <summary>
/// A file or folder that was moved or renamed within a storage location, or into another (<see cref="ToLocation"/>), by its
/// paths there; a folder with all that's in it.
/// </summary>
/// <param name="Location">The location's name</param>
/// <param name="From">Where it was, such as <c>films/new</c></param>
/// <param name="To">Where it is now, such as <c>films/2026</c></param>
public sealed record ItemMove(string Location, string From, string To)
{
    private const string Scheme = "location";

    /// <summary>
    /// The name of the location it's in now, or <c>null</c> where it's still in <see cref="Location"/>.
    /// </summary>
    public string? ToLocation { get; init; }

    /// <summary>
    /// Whether what's at <paramref name="path"/> in the location is what moved, or in it.
    /// </summary>
    public bool Moves(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return path == From || path.StartsWith(From + "/", StringComparison.Ordinal);
    }

    /// <summary>
    /// Where what was at <paramref name="path"/> in the location is now: there still, if it isn't in what moved.
    /// </summary>
    public string Of(string path) => Moves(path) ? (To + path[From.Length..]).TrimStart('/') : path;

    /// <summary>
    /// What <paramref name="reference"/>, such as a transfer's destination, is after the move: the same, unless it's in the
    /// location and in what moved.
    /// </summary>
    public Uri Of(Uri reference)
    {
        if (PathOf(reference) is not { } path || !Moves(path))
        {
            return reference;
        }
        var moved = string.Join('/', Of(path).Split('/').Select(Uri.EscapeDataString));
        return new Uri($"{Scheme}://{ToLocation ?? Location}/{moved}{(moved.Length > 0 && reference.AbsolutePath.EndsWith('/') ? "/" : "")}");
    }

    /// <summary>
    /// The path in the location <paramref name="reference"/> names, or <c>null</c> for one elsewhere.
    /// </summary>
    public string? PathOf(Uri reference)
    {
        ArgumentNullException.ThrowIfNull(reference);
        return reference.IsAbsoluteUri && reference.Scheme == Scheme && string.Equals(reference.Host, Location, StringComparison.OrdinalIgnoreCase)
            ? Uri.UnescapeDataString(reference.AbsolutePath).Trim('/')
            : null;
    }

    /// <summary>
    /// What <paramref name="shown"/> is after the move, where something at <paramref name="path"/> in the location was, as
    /// it's shown to the user (<see cref="TransferFile.Location"/>): a path on a disk, or an address, that ends with its path. Only
    /// for a move within the location.
    /// </summary>
    public string? Shown(string? shown, string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var now = Of(path);
        foreach (var form in new Func<string, string>[] { same => same, same => same.Replace('/', '\\'), same => string.Join('/', same.Split('/').Select(Uri.EscapeDataString)) })
        {
            if (shown?.EndsWith(form(path), StringComparison.Ordinal) == true)
            {
                return shown[..^form(path).Length] + form(now);
            }
        }
        return shown;
    }
}
