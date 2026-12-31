namespace Naqel.Plugins;

/// <summary>
/// What a transfer holds, as its engine knows it before it saves anything, by which the user's rules say where it goes
/// (<see cref="IEngineHost.PlaceAsync"/>).
/// </summary>
public sealed record TransferContent
{
    /// <summary>Its files, or those known so far, whose names say what they are, such as videos.</summary>
    public IReadOnlyList<ContentFile> Files { get; init; } = [];

    /// <summary>
    /// What else is known of it, which a rule's folder can have in its name: <c>title</c>, <c>artist</c>, <c>channel</c>
    /// and <c>playlist</c>, each where there is one.
    /// </summary>
    public IReadOnlyDictionary<string, string> Values { get; init; } = new Dictionary<string, string>();
}

/// <summary>
/// A file of a transfer, before it's saved.
/// </summary>
/// <param name="Name">Its name, with its extension</param>
/// <param name="Length">Its size in bytes, or <c>null</c> when it isn't known</param>
public sealed record ContentFile(string Name, long? Length);
