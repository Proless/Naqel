using Naqel.Core.Tests.Fakes;
using Naqel.Files;

namespace Naqel.Core.Tests.Storage;

public sealed class FileSystemsTests
{
    // A container whose /downloads was on the system's disk until the host mounted a share there, with one mounted in
    // it, a folder with a space, and /old/deep, over which another disk was mounted at /old later
    private static readonly string[] MountInfo =
    [
        "163 90 0:50 / / rw,relatime master:3 - overlay overlay rw,lowerdir=/a:/b",
        "164 163 0:52 / /proc rw,nosuid - proc proc rw",
        "180 163 8:1 /srv/downloads /downloads rw,relatime master:1 - ext4 /dev/sda1 rw,discard",
        "181 180 0:54 / /downloads rw,noatime master:426 - nfs4 10.1.0.2:/downloads rw,vers=4.2",
        "182 181 0:55 / /downloads/films rw,noatime - cifs //nas/films rw",
        @"183 163 8:17 / /my\040disk rw - xfs /dev/sdb1 rw",
        "184 163 8:33 / /old/deep rw - ext4 /dev/sdc1 rw",
        "185 163 8:49 / /old rw - btrfs /dev/sdd1 rw",
        "cut off"
    ];

    [Theory]
    [InlineData("/", "overlay", "overlay", "/")]
    [InlineData("/downloads", "nfs4", "10.1.0.2:/downloads", "/downloads")]
    [InlineData("/downloads/music", "nfs4", "10.1.0.2:/downloads", "/downloads")]
    [InlineData("/downloads/films/new", "cifs", "//nas/films", "/downloads/films")]
    [InlineData("/downloads/films2", "nfs4", "10.1.0.2:/downloads", "/downloads")]
    [InlineData("/downloads2", "overlay", "overlay", "/")]
    [InlineData("/my disk/a", "xfs", "/dev/sdb1", "/my disk")]
    [InlineData("/old/deep", "btrfs", "/dev/sdd1", "/old")]
    public void A_folder_is_on_the_mount_its_path_leads_to(string path, string fileSystem, string device, string folder) =>
        Assert.Equal((fileSystem, device, folder), FileSystems.MountOf(MountInfo, path));

    [Fact]
    public void Without_a_mount_for_the_root_there_is_nothing_to_say() => Assert.Null(FileSystems.MountOf([], "/downloads"));

#if NET
    [Fact]
    public void Links_on_the_way_to_a_folder_are_followed()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Mounts are looked up by their paths only on Linux");
        using var temp = new TempDirectory();
        var real = Directory.CreateDirectory(temp.File("real/inner")).FullName;
        Directory.CreateSymbolicLink(temp.File("relative"), "./real");
        Directory.CreateSymbolicLink(temp.File("absolute"), temp.File("relative"));

        Assert.Equal(FileSystems.Resolve(real), FileSystems.Resolve(temp.File("absolute/inner")));
        Assert.EndsWith("/real/inner", FileSystems.Resolve(temp.File("absolute/inner")), StringComparison.Ordinal);
        // One that isn't there is what it was
        Assert.Equal(temp.File("absolute/gone"), FileSystems.Resolve(temp.File("absolute/gone")));
    }
#endif
}
