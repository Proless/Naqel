using System.Text.Json.Serialization;
using Naqel.Plugins;

namespace Naqel.Contracts;

/// <summary>
/// Something that changed, reported through <see cref="INaqel.SubscribeAsync"/>.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(JobChanged), "job")]
[JsonDerivedType(typeof(JobsProgressed), "progress")]
[JsonDerivedType(typeof(InteractionAsked), "asked")]
[JsonDerivedType(typeof(InteractionEnded), "ended")]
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
/// A job was added, started, changed its state, completed, failed, was removed, or its labels or data changed.
/// </summary>
public sealed record JobChanged : NaqelEvent
{
    /// <summary>What happened.</summary>
    public required JobEventKind Kind { get; init; }

    /// <summary>The job, as it is after the change.</summary>
    public required JobInfo Job { get; init; }

    /// <summary>The state it had before, when its state changed.</summary>
    public JobState? PreviousState { get; init; }
}

/// <summary>
/// The progress of the jobs that made progress since the last report, a few times a second.
/// </summary>
public sealed record JobsProgressed : NaqelEvent
{
    /// <summary>The jobs and their progress.</summary>
    public required IReadOnlyList<JobProgress> Jobs { get; init; }
}

/// <summary>
/// A job's progress.
/// </summary>
/// <param name="JobId">The job</param>
/// <param name="Progress">How far it got, and how fast it goes</param>
public sealed record JobProgress(string JobId, JobSnapshot Progress);

/// <summary>
/// A plugin asked the user a question.
/// </summary>
public sealed record InteractionAsked : NaqelEvent
{
    /// <summary>The question.</summary>
    public required InteractionInfo Interaction { get; init; }
}

/// <summary>
/// A question doesn't wait any more: it was answered, or its job was removed or paused.
/// </summary>
public sealed record InteractionEnded : NaqelEvent
{
    /// <summary>The question's id.</summary>
    public required string InteractionId { get; init; }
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
/// second at most, next to the jobs' progress.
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
