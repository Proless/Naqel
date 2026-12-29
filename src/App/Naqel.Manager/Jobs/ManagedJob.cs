using Naqel.Plugins;

namespace Naqel.Manager;

/// <summary>
/// A job and what the manager holds for it. Changed only under the manager's lock.
/// </summary>
internal sealed class ManagedJob(JobInfo info, ITransferEngine? engine, string? engineJobId, LinkPasswords? passwords = null)
{
    /// <summary>The job's links with the passwords in them, where they have some, which only its engine gets.</summary>
    public LinkPasswords? Passwords { get; set; } = passwords;

    /// <summary>What the job is now, without its links' passwords; replaced, never changed, so it can be handed out.</summary>
    public JobInfo Info
    {
        get;
        set => field = Passwords?.Hide(value) ?? value;
    } = passwords?.Hide(info) ?? info;

    /// <summary>The engine that runs the job, or <c>null</c> when it isn't available.</summary>
    public ITransferEngine? Engine { get; set; } = engine;

    /// <summary>The engine's job, once the engine started or reattached it.</summary>
    public IEngineJob? EngineJob { get; set; }

    /// <summary>The engine's id for the job, kept to reattach it after a restart.</summary>
    public string? EngineJobId { get; set; } = engineJobId;

    /// <summary>The state the engine last reported, which the job takes on once its completion steps ran.</summary>
    public JobState EngineState { get; set; } = info.State;

    /// <summary>The last message made before the engine last started the job; the engine's reports up to it are stale.</summary>
    public long StartedAfter { get; set; }

    /// <summary>How many prompts about the job are open; while any is, the job awaits the user's response.</summary>
    public int OpenPrompts { get; set; }

    /// <summary>Whether it was looked whether the disk has room for the job since the engine last started it.</summary>
    public bool HasRoom { get; set; }

    /// <summary>When the job was first asked to come back later without having moved anything since, if it was.</summary>
    public DateTimeOffset? WaitingSince { get; set; }

    /// <summary>How much the job had moved when it was, which more than starts the time anew.</summary>
    public long TransferredWhenWaiting { get; set; }

    /// <summary>
    /// How many moves of its files it's stopped for: until they're done it doesn't start, and what its engine says of having
    /// stopped changes nothing about it.
    /// </summary>
    public int Holds { get; set; }

    /// <summary>Stops the completion steps, when they run.</summary>
    public CancellationTokenSource? Finishing { get; set; }

    public JobRequest Request => new(Info.Id, LinkPasswords.Whole(Info.Reference, Passwords?.Reference), LinkPasswords.Whole(Info.Destination, Passwords?.Destination)) { Resolver = Info.Resolver, Limits = Info.Limits, WriteMode = Info.WriteMode, Move = Info.Move, Settings = Info.Settings };

    public StoredJob Stored => new(Info, EngineJobId);
}
