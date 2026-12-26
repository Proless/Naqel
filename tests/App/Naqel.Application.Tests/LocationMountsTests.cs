using Naqel.Storage;

namespace Naqel.Application.Tests;

/// <summary>
/// When what a location's folder was on counts as gone, from what the system says it's on now.
/// </summary>
public sealed class LocationMountsTests
{
    private static readonly StorageDetails System = new() { Mount = "/data", Backend = "/dev/sda1", BackendType = "ext4", Available = 1 };

    [Theory]
    // As it was, or on another disk or share in the same place, which someone mounted there
    [InlineData("/mnt/nas", "nas:/films", "nfs4", true, "/mnt/nas", "nas:/films", "nfs4", false)]
    [InlineData("/mnt/nas", "nas:/films", "nfs4", true, "/mnt/nas", "other:/films", "cifs", false)]
    [InlineData("/mnt/disk", "/dev/sdb1", "ext4", true, "/mnt/disk", "/dev/sdc1", "ext4", false)]
    // One mounted where there was none
    [InlineData("/", "/dev/sda1", "ext4", false, "/mnt/nas", "nas:/films", "nfs4", false)]
    // Nothing is mounted there now, only on a folder above
    [InlineData("/mnt/nas", "nas:/films", "nfs4", true, "/", "/dev/sda1", "ext4", true)]
    [InlineData("/mnt/disk", "/dev/sdb1", "ext4", true, "/mnt", "/dev/sdc1", "ext4", true)]
    [InlineData("/mnt/nas", "nas:/films", "nfs4", true, "/mnt/na", "/dev/sdc1", "nfs4", false)]
    // In a container, the folder is still a mount, of the host's disk below the share
    [InlineData("/downloads", "nas:/films", "nfs4", true, "/downloads", "/dev/sdc1", "ext4", true)]
    [InlineData("/downloads", "/dev/sdb1", "ext4", true, "/downloads", "/dev/sda1", "ext4", true)]
    [InlineData("/downloads", "/dev/sda1", "ext4", false, "/downloads", "/dev/sda1", "ext4", false)]
    // Mounted once it's used, which failed
    [InlineData("/mnt/nas", "nas:/films", "nfs4", true, "/mnt/nas", "systemd-1", "autofs", true)]
    public void Whats_gone_is_told_from_whats_there_now(string mount, string backend, string type, bool apart, string nowMount, string nowBackend, string nowType, bool gone)
    {
        var was = new LocationMounts.HeldBy(mount + "/films", mount, backend, type, apart);
        var now = new StorageDetails { Mount = nowMount, Backend = nowBackend, BackendType = nowType, Available = 1 };

        Assert.Equal(gone, LocationMounts.IsGone(was, now, System));
    }

    [Fact]
    public void A_drive_nothing_can_be_said_of_is_gone()
    {
        var was = new LocationMounts.HeldBy(@"E:\films", @"E:\", @"E:\", "NTFS", Apart: true);

        Assert.True(LocationMounts.IsGone(was, new StorageDetails(), System));
        Assert.False(LocationMounts.IsGone(was, new StorageDetails { Available = 1 }, System));
    }
}
