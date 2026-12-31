using System.Text.Json.Serialization;
using Naqel.Plugins;

namespace Naqel.Contracts;

/// <summary>
/// Something that changed, reported through <see cref="INaqel.SubscribeAsync"/>.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(TransferChanged), "transfer")]
[JsonDerivedType(typeof(TransfersProgressed), "progress")]
[JsonDerivedType(typeof(PromptOpened), "prompt-opened")]
[JsonDerivedType(typeof(PromptClosed), "prompt-closed")]
[JsonDerivedType(typeof(LocationsChanged), "locations")]
[JsonDerivedType(typeof(AccountsChanged), "accounts")]
[JsonDerivedType(typeof(PluginsChanged), "plugins")]
[JsonDerivedType(typeof(EnginesChanged), "engines")]
[JsonDerivedType(typeof(EnginesProgressed), "engine-facts")]
[JsonDerivedType(typeof(SettingsChanged), "settings")]
public abstract record NaqelEvent
{
    /// <summary>When it happened.</summary>
    public DateTimeOffset Time { get; init; }
}

/// <summary>
/// A transfer was added, started, changed its state, completed, failed, was removed, or its labels or data changed.
/// </summary>
public sealed record TransferChanged : NaqelEvent
{
    /// <summary>What happened.</summary>
    public required TransferEventKind Kind { get; init; }

    /// <summary>The transfer, as it is after the change.</summary>
    public required TransferInfo Transfer { get; init; }

    /// <summary>The state it had before, when its state changed.</summary>
    public TransferStatus? PreviousState { get; init; }
}

/// <summary>
/// The progress of the transfers that made progress since the last report, a few times a second.
/// </summary>
public sealed record TransfersProgressed : NaqelEvent
{
    /// <summary>The transfers and their progress.</summary>
    public required IReadOnlyList<TransferReport> Transfers { get; init; }
}

/// <summary>
/// A transfer's progress.
/// </summary>
/// <param name="TransferId">The transfer</param>
/// <param name="Progress">How far it got, and how fast it goes</param>
public sealed record TransferReport(string TransferId, TransferSnapshot Progress);

/// <summary>
/// A plugin prompted the user.
/// </summary>
public sealed record PromptOpened : NaqelEvent
{
    /// <summary>The prompt.</summary>
    public required PromptInfo Prompt { get; init; }
}

/// <summary>
/// A prompt closed: the user responded, or its transfer was removed or paused.
/// </summary>
public sealed record PromptClosed : NaqelEvent
{
    /// <summary>The prompt's id.</summary>
    public required string PromptId { get; init; }
}

/// <summary>
/// A storage location was added or removed.
/// </summary>
public sealed record LocationsChanged : NaqelEvent;

/// <summary>
/// An account was signed in to or out of.
/// </summary>
public sealed record AccountsChanged : NaqelEvent;

/// <summary>
/// A plugin was installed or removed, or one of its settings changed.
/// </summary>
public sealed record PluginsChanged : NaqelEvent;

/// <summary>
/// An engine or a resolver came or went, as plugins were installed, removed, turned on or off, or the resolvers' order
/// changed; list them again (<see cref="IEngineOperations.ListAsync"/>, <see cref="IResolverOperations.ListAsync"/>).
/// </summary>
public sealed record EnginesChanged : NaqelEvent;

/// <summary>
/// The facts of the engines whose facts changed since the last time, such as how fast they transfer; a few times a
/// second at most, next to the transfers' progress.
/// </summary>
public sealed record EnginesProgressed : NaqelEvent
{
    /// <summary>The engines and their facts.</summary>
    public required IReadOnlyList<EngineFacts> Engines { get; init; }
}

/// <summary>
/// Naqel's settings changed.
/// </summary>
public sealed record SettingsChanged : NaqelEvent
{
    /// <summary>The settings as they are now.</summary>
    public required NaqelSettings Settings { get; init; }
}
