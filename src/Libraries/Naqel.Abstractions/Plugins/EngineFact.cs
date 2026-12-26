namespace Naqel.Plugins;

/// <summary>
/// Something an engine has to say about itself or one of its jobs, such as its port or a torrent's peers, as data the
/// UIs show as they show everything else: its kind says how its value reads, so sizes and rates read the
/// same everywhere. Its title, and a text's value, are English: the plugin's catalogs word them as
/// <c>facts.&lt;key&gt;.title</c> and <c>facts.&lt;key&gt;.values.&lt;text&gt;</c>.
/// </summary>
/// <param name="Key">Its stable name, such as <c>peers</c></param>
/// <param name="Title">What it is, to show, such as <c>Peers</c></param>
/// <param name="Kind">What its value is</param>
public sealed record EngineFact(string Key, string Title, FactKind Kind)
{
    /// <summary>Its value, for every kind but <see cref="FactKind.Text"/>.</summary>
    public double? Number { get; init; }

    /// <summary>Its value, for <see cref="FactKind.Text"/>.</summary>
    public string? Text { get; init; }

    /// <summary>A fact that's a text.</summary>
    public static EngineFact TextOf(string key, string title, string text) => new(key, title, FactKind.Text) { Text = text };

    /// <summary>A fact that's a number of a kind, such as bytes.</summary>
    public static EngineFact NumberOf(string key, string title, FactKind kind, double number) => new(key, title, kind) { Number = number };
}

/// <summary>
/// What a fact's value is, so it reads as values of its kind do everywhere.
/// </summary>
public enum FactKind
{
    /// <summary>A text, shown as it is.</summary>
    Text,

    /// <summary>A number of things, such as peers.</summary>
    Count,

    /// <summary>A size in bytes.</summary>
    Bytes,

    /// <summary>A speed in bytes a second.</summary>
    Rate,

    /// <summary>A ratio, such as what was uploaded to what was downloaded.</summary>
    Ratio,

    /// <summary>How long something is, in seconds, such as a video.</summary>
    Duration,

    /// <summary>A share of a whole, from 0 to 1, such as how much of a torrent a peer has; shown as a percentage.</summary>
    Percent,

    /// <summary>
    /// When something happened or will, in seconds since 1970 began (UTC), such as when a file was added; shown in the
    /// user's own time.
    /// </summary>
    Time
}
