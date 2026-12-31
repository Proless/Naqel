using Naqel.Files;
using Naqel.Plugins;
using Naqel.Storage;

namespace Naqel.Manager;

/// <summary>
/// What a <see cref="TransferManager"/> works with.
/// </summary>
public sealed class TransferManagerOptions
{
    /// <summary>
    /// The engines, in order: a new transfer goes to the first that handles its source, so engines for particular
    /// protocols come before Naqel's own engine, which handles anything its resolvers do. The resolvers plugins added to
    /// that one go right before it.
    /// </summary>
    public IList<ITransferEngine> Engines { get; } = new List<ITransferEngine>();

    /// <summary>
    /// The names of the resolvers in the order the user wants a new transfer to go to the first that takes it
    /// (<see cref="ResolverCatalog.Order"/>); empty for the engines' order.
    /// </summary>
    public IReadOnlyList<string> ResolverOrder { get; set; } = [];

    /// <summary>
    /// What follows the transfers' events.
    /// </summary>
    public IList<ITransferObserver> Observers { get; } = new List<ITransferObserver>();

    /// <summary>
    /// The storage locations transfers save to and read from. Give the same instance to Naqel's own engine as a source and
    /// target resolver, so its transfers can use them.
    /// </summary>
    public StorageLocations Locations { get; set; } = new();

    /// <summary>
    /// Whether engines may read and write files anywhere on this computer through <c>file:</c> links, as on the
    /// desktop; otherwise only in storage locations, as on a server (<see cref="IEngineHost.TryLocate"/>).
    /// </summary>
    public bool LocalFiles { get; set; } = true;

    /// <summary>
    /// The folder on this computer that transfers' work folders are in (<see cref="ITransferFiles.WorkFolder"/>), of this manager alone:
    /// those of transfers it doesn't know are deleted as it starts. One of its own under the system's temp folder, unless said.
    /// </summary>
    public string WorkFolder { get; set; } = Path.Combine(Path.GetTempPath(), "naqel-work-" + Guid.NewGuid().ToString("N"));

    /// <summary>
    /// The most bytes transfers may have in <see cref="WorkFolder"/> together, or <c>null</c> for all its disk has available but
    /// 2 GB, which always stays available there.
    /// </summary>
    public long? WorkFolderLimit { get; set; }

    /// <summary>
    /// Whether transfers work in their folders also where they could do without, if there's room for all of what they'd have there
    /// (<see cref="ITransferFiles.PrefersWorkFolder"/>): Naqel's own engine then collects a file first that goes to a target that
    /// can't continue an interrupted one.
    /// </summary>
    public bool PrefersWorkFolder { get; set; }

    /// <summary>
    /// The folders transfers' work folders were in before (<see cref="TransferManager.SetWorkFolderAsync"/>), where transfers may have
    /// content still, which they go on with.
    /// </summary>
    public IReadOnlyList<string> FormerWorkFolders { get; set; } = [];

    /// <summary>
    /// Says why a folder that transfers' work folders are in can't be used now, such as one on a share that isn't mounted, or
    /// <c>null</c> where it can; asked before a transfer writes there, anew where <c>fresh</c>, or as it was a moment ago. The transfers
    /// that need it wait then. <c>null</c> to never ask. It answers soon, whatever the disk or share does.
    /// </summary>
    public Func<string, bool, CancellationToken, Task<TransferError?>>? WorkFolderMissing { get; set; }

    /// <summary>
    /// Says which folder transfers work in that save to a location that's a folder of this computer, given that folder: one in it, on
    /// the same disk, so what they made there is only renamed; or <c>null</c> for <see cref="WorkFolder"/>. It's of this manager
    /// alone too, has no limit but the 2 GB, and is among <see cref="FormerWorkFolders"/> of managers after this one. Only asked
    /// for engines that need a folder of this computer. <c>null</c> to never ask.
    /// </summary>
    public Func<string, CancellationToken, Task<string?>>? WorkFolderWithin { get; set; }

    /// <summary>
    /// How many bytes the disk a folder is on has available, and in all; tests say what they need.
    /// </summary>
    internal Func<string, (long Available, long Total)> DiskOf { get; set; } = folder =>
    {
        try
        {
            var disk = new DriveInfo(OperatingSystem.IsWindows() ? Path.GetPathRoot(folder)! : folder);
            return (disk.AvailableFreeSpace, disk.TotalSize);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // Nobody can say, such as of a network share by its name on Windows, so writing there will
            return (long.MaxValue, long.MaxValue);
        }
    };

    /// <summary>
    /// What a folder transfers save to is on, and how much room that has; tests say what they need.
    /// </summary>
    internal Func<string, Task<StorageDetails>> DiskDetailsOf { get; set; } = folder => new FileStorage(folder).GetDetailsAsync(CancellationToken.None);

    /// <summary>
    /// Whether a transfer's finished files that another engine takes, such as a torrent file downloaded over HTTP, continue
    /// as that engine's transfers, into the same destination.
    /// </summary>
    public bool StartFollowUps { get; set; } = true;

    /// <summary>
    /// Whether the files transfers save are read back and compared with what was transferred, before they get their names
    /// (<see cref="TransferOptions.ReadBack"/>): what Naqel's own engine transfers, and what others save through
    /// <see cref="ITransferFiles"/> where that copies.
    /// </summary>
    public bool CheckSavedFiles { get; set; }

    /// <summary>
    /// What says where the transfers go that the rules place (<see cref="TransferInfo.ByRules"/>), or <c>null</c> to leave each where
    /// it was added to go.
    /// </summary>
    public ITransferPlacement? Placement { get; set; }

    /// <summary>
    /// The ways to sign in to services, which plugins bring.
    /// </summary>
    public IList<IAccountProvider> AccountProviders { get; } = new List<IAccountProvider>();

    /// <summary>
    /// Where accounts' secrets and secret settings are kept; in memory by default.
    /// </summary>
    public ISecretStore Secrets { get; set; } = new MemorySecretStore();

    /// <summary>
    /// Where transfers are kept; in memory by default.
    /// </summary>
    public ITransferStore Store { get; set; } = new MemoryTransferStore();

    /// <summary>
    /// How many transfers may run at once; the others wait in the queue. Transfers that are seeding or finishing don't count.
    /// </summary>
    public int MaxActiveTransfers
    {
        get;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
            field = value;
        }
    } = 3;

    /// <summary>
    /// How many transfers may run at once with one site or server (<see cref="TransferHost"/>), 0 for no limit but
    /// <see cref="MaxActiveTransfers"/>; the others wait in the queue, while transfers with other ends go on.
    /// </summary>
    public int MaxActiveTransfersPerHost
    {
        get;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            field = value;
        }
    }

    /// <summary>
    /// The clock for the transfers' times.
    /// </summary>
    public TimeProvider TimeProvider { get; set; } = TimeProvider.System;
}
