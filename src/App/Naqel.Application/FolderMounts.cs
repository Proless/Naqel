using System.Collections.Concurrent;
using System.Text.Json;
using Naqel.Contracts;
using Naqel.Files;
using Naqel.Manager;
using Naqel.Plugins;
using Naqel.Storage;

namespace Naqel.Application;

/// <summary>
/// Whether what holds folders of this computer is there, such as the locations' and the work folder: the network share or
/// the disk each was on when it was last seen. Without it the folder is only one on the disk below, where nothing that
/// belongs on the share may be saved, nor is what's on the share found. What a folder was on is learnt as it's used, so
/// there's nothing to set up.
/// </summary>
/// <param name="store">Where what each was on is kept</param>
/// <param name="scope">What it's kept under there</param>
/// <param name="data">Naqel's data folder, on the system's own disk</param>
/// <param name="time">The clock</param>
/// <param name="changed">Called when what a folder is on went missing, or came back</param>
internal sealed class FolderMounts(ISettingsStore store, string scope, string data, TimeProvider time, Action<FileStorage> changed)
{
    // How long an answer counts, as every transfer that may start asks
    private static readonly TimeSpan KeptFor = TimeSpan.FromSeconds(1);

    // How long the system has to answer; a share whose server is off may never do. Transfers wait meanwhile, but only once, as
    // what hasn't answered isn't waited for again
    private static readonly TimeSpan AnswersWithin = TimeSpan.FromSeconds(3);

    private readonly ConcurrentDictionary<string, HeldBy> _was = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, Look> _looks = new(StringComparer.Ordinal);
    private readonly FileStorage _data = new(data);

    /// <summary>Reads what each folder was on, as Naqel starts.</summary>
    public async Task LoadAsync(CancellationToken cancellationToken)
    {
        foreach (var (name, json) in await store.GetAllAsync(scope, cancellationToken).ConfigureAwait(false))
        {
            if (JsonSerializer.Deserialize<HeldBy>(json) is { } was)
            {
                _was[name] = was;
            }
        }
    }

    /// <summary>What a folder lacks, or <c>null</c> where it's there.</summary>
    /// <param name="name">What it's known by, such as its location's name, also as that gets another folder</param>
    /// <param name="folder">The folder</param>
    /// <param name="fresh">Whether to look now, not to take what was seen a moment ago</param>
    /// <param name="cancellationToken">Stops waiting</param>
    public async Task<MissingStorage?> MissingAsync(string name, FileStorage folder, bool fresh, CancellationToken cancellationToken)
    {
        Look look;
        lock (_looks)
        {
            var known = _looks.GetValueOrDefault(name);
            // One that's still looking isn't asked beside, as each may hold a thread for good
            var goesOn = known != null && known.Folder == folder && (known.Seen is { IsCompleted: false } || !fresh && time.GetUtcNow() - known.At < KeptFor);
            _looks[name] = look = goesOn ? known! : new Look(folder, time.GetUtcNow(), SeeAsync(folder)) { Missing = known?.Missing };
        }
        StorageDetails? now = null;
        StorageDetails system = new();
        try
        {
            (now, system) = await (look.Silent ? look.Seen.WaitAsync(TimeSpan.Zero, cancellationToken) : look.Seen.WaitAsync(AnswersWithin, cancellationToken)).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            look.Silent = true;
        }
        var was = _was.TryGetValue(name, out var kept) && kept.Path == folder.Root ? kept : null;
        var missing = now == null ? new MissingStorage(was?.Backend ?? folder.Root, Silent: true) : was != null && IsGone(was, now, system) ? new MissingStorage(was.Backend, Silent: false) : null;
        if (missing == null && now is { Backend: { } backend, Mount: { } mount })
        {
            var held = new HeldBy(folder.Root, mount, backend, now.BackendType ?? "", Apart: backend != system.Backend);
            if (held != was)
            {
                _was[name] = held;
                await store.SetAsync(scope, [new(name, JsonSerializer.Serialize(held))], cancellationToken).ConfigureAwait(false);
            }
        }
        var before = look.Missing;
        look.Missing = missing;
        if (before != missing)
        {
            changed(folder);
        }
        return missing;
    }

    /// <summary>Whether a folder is there, and on a disk of this computer rather than on a network share.</summary>
    /// <param name="name">What it's known by (<see cref="MissingAsync"/>)</param>
    /// <param name="folder">The folder</param>
    /// <param name="cancellationToken">Stops waiting</param>
    public async Task<bool> IsOnDiskAsync(string name, FileStorage folder, CancellationToken cancellationToken) =>
        await MissingAsync(name, folder, fresh: false, cancellationToken).ConfigureAwait(false) == null && _was.TryGetValue(name, out var held) && held.Path == folder.Root && IsDisk(held);

    /// <summary>Forgets what a folder was on: it isn't used anymore, or the user goes on with what it's on now.</summary>
    public async Task ForgetAsync(string name, CancellationToken cancellationToken)
    {
        await store.SetAsync(scope, [new(name, null)], cancellationToken).ConfigureAwait(false);
        _was.TryRemove(name, out _);
        lock (_looks)
        {
            _looks.TryRemove(name, out _);
        }
    }

    private async Task<(StorageDetails Now, StorageDetails System)> SeeAsync(FileStorage folder)
    {
        var system = _data.GetDetailsAsync(CancellationToken.None);
        return (await folder.GetDetailsAsync(CancellationToken.None).ConfigureAwait(false), await system.ConfigureAwait(false));
    }

    /// <summary>Whether what a folder was on isn't what it's on now, but gone, as far as can be told.</summary>
    /// <param name="was">What it was on</param>
    /// <param name="now">What it's on now</param>
    /// <param name="system">What Naqel's own data is on</param>
    internal static bool IsGone(HeldBy was, StorageDetails now, StorageDetails system)
    {
        // Nothing can be said of it, such as a drive that isn't there on Windows, or a mount that broke
        if (now.Mount == null)
        {
            return now.Available == null;
        }
        // Mounted only once it's used, and it couldn't be
        if (now.BackendType == "autofs")
        {
            return true;
        }
        // Nothing is mounted where it was, only on a folder above
        if (was.Mount != now.Mount && was.Mount.StartsWith(now.Mount.EndsWith('/') ? now.Mount : now.Mount + "/", StringComparison.Ordinal))
        {
            return true;
        }
        // In a container the folder stays a mount of its own, of the host's disk where the share isn't there
        return IsNetwork(was.Type) && !IsNetwork(now.BackendType ?? "") || was.Apart && now.Backend == system.Backend;
    }

    private static bool IsNetwork(string type) =>
        type is "nfs" or "nfs4" or "cifs" or "smb3" or "smbfs" or "9p" or "ceph" or "glusterfs" or "afs" or "davfs" || type.StartsWith("fuse.", StringComparison.Ordinal);

    /// <summary>Whether what a folder is on is a disk of this computer rather than a network share.</summary>
    internal static bool IsDisk(HeldBy held) => !IsNetwork(held.Type) && !(OperatingSystem.IsWindows() && IsNetworkDrive(held.Backend));

    // Windows says of a share what its server's file system is
    private static bool IsNetworkDrive(string volume)
    {
        try
        {
            return volume.StartsWith(@"\\", StringComparison.Ordinal) || new DriveInfo(volume).DriveType == DriveType.Network;
        }
        catch (ArgumentException)
        {
            // A volume without a letter is a disk's
            return false;
        }
    }

    /// <summary>What a folder was on.</summary>
    /// <param name="Path">The folder</param>
    /// <param name="Mount">Where that was mounted</param>
    /// <param name="Backend">What it was, such as <c>10.0.0.2:/films</c></param>
    /// <param name="Type">Its file system</param>
    /// <param name="Apart">Whether it was another than the one Naqel's own data is on</param>
    internal sealed record HeldBy(string Path, string Mount, string Backend, string Type, bool Apart);

    private sealed class Look(FileStorage folder, DateTimeOffset at, Task<(StorageDetails Now, StorageDetails System)> seen)
    {
        public FileStorage Folder => folder;

        public DateTimeOffset At => at;

        public Task<(StorageDetails Now, StorageDetails System)> Seen => seen;

        public bool Silent { get; set; }

        public MissingStorage? Missing { get; set; }
    }
}

/// <summary>What a folder lacks.</summary>
/// <param name="Backend">What isn't there, such as <c>10.0.0.2:/films</c></param>
/// <param name="Silent">Whether it's there, but doesn't answer</param>
internal sealed record MissingStorage(string Backend, bool Silent)
{
    /// <summary>What an operation on the location fails with.</summary>
    public NaqelException For(string title) => ErrorMessages.Create(NaqelErrorCode.InvalidState, Key, ("backend", Backend), ("name", title));

    /// <summary>What a transfer that uses the location waits with. The UIs word it themselves, whatever engine runs the transfer.</summary>
    public TransferError ErrorFor(string title)
    {
        var error = For(title);
        return new TransferError(TransferErrorKind.Network, error.Message, IsTransient: true) { Key = $"naqel.{Key}", Arguments = error.Arguments.ToDictionary(StringComparer.Ordinal) };
    }

    private string Key => Silent ? "locations.silent" : "locations.missing";
}
