using Microsoft.Extensions.Configuration;
using Naqel.Application;
using Naqel.Contracts;

namespace Naqel.Server.Tests;

/// <summary>
/// What a server is started with, from its configuration: environment variables and command line options alike.
/// </summary>
public sealed class ConfigurationTests
{
    private static NaqelAppOptions Options(params (string Key, string? Value)[] settings) =>
        NaqelServer.Options(new ConfigurationBuilder().AddInMemoryCollection(settings.Select(setting => KeyValuePair.Create(setting.Key, setting.Value))).Build());

    [Fact]
    public void The_work_folder_is_a_full_path_with_a_limit_or_naqels_own_with_its_default()
    {
        var options = Options(("WorkFolder", "work"), ("WorkFolderLimit", "500GB"));

        Assert.Equal((Path.GetFullPath("work"), 500_000_000_000), (options.WorkFolder, options.WorkFolderLimit));
        options = Options(("WorkFolder", ""), ("WorkFolderLimit", ""));
        Assert.Equal((null, null), (options.WorkFolder, options.WorkFolderLimit));
    }

    [Fact]
    public void A_limit_that_isnt_a_size_keeps_the_server_from_starting()
    {
        var error = Assert.Throws<InvalidOperationException>(() => Options(("WorkFolderLimit", "plenty")));

        Assert.Equal("WorkFolderLimit (NAQEL_WORKFOLDERLIMIT) is \"plenty\", which isn't a size, such as 500GB, or 0 for no limit", error.Message);
    }

    [Theory]
    [InlineData(null, WorkFolderUse.WhenNeeded)]
    [InlineData("", WorkFolderUse.WhenNeeded)]
    [InlineData("when-needed", WorkFolderUse.WhenNeeded)]
    [InlineData("When-There-Is-Room", WorkFolderUse.WhenThereIsRoom)]
    public void The_work_folder_is_used_when_its_needed_unless_told_otherwise(string? text, WorkFolderUse use) =>
        Assert.Equal(use, Options(("WorkFolderUse", text)).WorkFolderUse);

    [Fact]
    public void Another_use_of_the_work_folder_keeps_the_server_from_starting()
    {
        var error = Assert.Throws<InvalidOperationException>(() => Options(("WorkFolderUse", "always")));

        Assert.Equal("WorkFolderUse (NAQEL_WORKFOLDERUSE) is \"always\", which is neither when-needed nor when-there-is-room", error.Message);
    }

    [Theory]
    [InlineData("0", 0)]
    [InlineData("1048576", 1_048_576)]
    [InlineData("500GB", 500_000_000_000)]
    [InlineData(" 1.5 tb ", 1_500_000_000_000)]
    [InlineData("20G", 20_000_000_000)]
    [InlineData("800 B", 800)]
    [InlineData("2GiB", 2_147_483_648)]
    [InlineData("1ki", 1024)]
    public void A_size_is_a_number_with_or_without_a_unit(string text, long bytes)
    {
        Assert.True(ByteSize.TryParse(text, out var parsed));
        Assert.Equal(bytes, parsed);
    }

    [Theory]
    [InlineData("")]
    [InlineData("GB")]
    [InlineData("-5GB")]
    [InlineData("5 GB free")]
    [InlineData("5X")]
    [InlineData("5i")]
    [InlineData("5iB")]
    [InlineData("1,5GB")]
    [InlineData("9999999PB")]
    [InlineData("99999999999999999999")]
    public void What_isnt_a_size_isnt_read_as_one(string text) => Assert.False(ByteSize.TryParse(text, out _));
}
