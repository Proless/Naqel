using Naqel.Plugins;

namespace Naqel.Manager;

/// <summary>
/// A transfer and what the manager holds for it. Changed only under the manager's lock.
/// </summary>
internal sealed class ManagedTransfer(TransferInfo info, ITransferEngine? engine, string? engineTransferId, LinkPasswords? passwords = null)
{
    /// <summary>The transfer's links with the passwords in them, where they have some, which only its engine gets.</summary>
    public LinkPasswords? Passwords { get; set; } = passwords;

    /// <summary>What the transfer is now, without its links' passwords; replaced, never changed, so it can be handed out.</summary>
    public TransferInfo Info
    {
        get;
        set => field = Passwords?.Hide(value) ?? value;
    } = passwords?.Hide(info) ?? info;

    /// <summary>The engine that runs the transfer, or <c>null</c> when it isn't available.</summary>
    public ITransferEngine? Engine { get; set; } = engine;

    /// <summary>The engine's transfer, once the engine started or reattached it.</summary>
    public IEngineTransfer? EngineTransfer { get; set; }

    /// <summary>The engine's id for the transfer, kept to reattach it after a restart.</summary>
    public string? EngineTransferId { get; set; } = engineTransferId;

    /// <summary>The state the engine last reported.</summary>
    public TransferStatus EngineState { get; set; } = info.State;

    /// <summary>The last message made before the engine last started the transfer; the engine's reports up to it are stale.</summary>
    public long StartedAfter { get; set; }

    /// <summary>How many prompts about the transfer are open; while any is, the transfer awaits the user's response.</summary>
    public int OpenPrompts { get; set; }

    /// <summary>Whether it was looked whether the disk has room for the transfer since the engine last started it.</summary>
    public bool HasRoom { get; set; }

    /// <summary>When the transfer was first asked to come back later without having moved anything since, if it was.</summary>
    public DateTimeOffset? WaitingSince { get; set; }

    /// <summary>How much the transfer had moved when it was, which more than starts the time anew.</summary>
    public long TransferredWhenWaiting { get; set; }

    /// <summary>
    /// How many moves of its files it's stopped for: until they're done it doesn't start, and what its engine says of having
    /// stopped changes nothing about it.
    /// </summary>
    public int Holds { get; set; }

    public TransferRequest Request => new(Info.Id, LinkPasswords.Whole(Info.Reference, Passwords?.Reference), LinkPasswords.Whole(Info.Destination, Passwords?.Destination)) { Resolver = Info.Resolver, Limits = Info.Limits, WriteMode = Info.WriteMode, Move = Info.Move, Settings = Info.Settings };

    public StoredTransfer Stored => new(Info, EngineTransferId);
}
