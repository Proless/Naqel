namespace Naqel.Plugins;

/// <summary>
/// What an engine found out about a link before a job is added for it (<see cref="ITransferEngine.InspectAsync"/>), and
/// the form it asks for the job with: what's there, such as a video's title and picture, and the settings that fit it,
/// such as the qualities the video has. All of it is data, which the UIs show as they show everything else.
/// </summary>
public sealed record LinkInspection
{
    /// <summary>What the link is, such as a video's title, or <c>null</c> where it doesn't say.</summary>
    public string? Title { get; init; }

    /// <summary>A small picture of it, such as a video's thumbnail; empty for none.</summary>
    public ReadOnlyMemory<byte> Image { get; init; }

    /// <summary>The picture's media type, such as <c>image/jpeg</c>.</summary>
    public string? ImageType { get; init; }

    /// <summary>What else there is to say about it, such as how long a video is; translated as every fact is.</summary>
    public IReadOnlyList<EngineFact> Facts { get; init; } = [];

    /// <summary>
    /// The settings a job for the link can have, in the order to show them: each has the key of one of the engine's
    /// <see cref="ITransferEngine.JobSettings"/>, with the choices and the default that fit this link. A setting that
    /// doesn't apply to it is left out.
    /// </summary>
    public IReadOnlyList<SettingDefinition> Settings { get; init; } = [];

    /// <summary>
    /// The keys of the <see cref="Settings"/> that change what the link is, such as a choice to take the whole playlist:
    /// the UIs have the engine inspect the link again, with the values chosen, when one of them changes.
    /// </summary>
    public IReadOnlyList<string> RefreshOn { get; init; } = [];
}
