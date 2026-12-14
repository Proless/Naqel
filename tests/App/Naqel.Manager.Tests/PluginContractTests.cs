using Naqel.Plugins;

namespace Naqel.Manager.Tests;

/// <summary>
/// Which plugins a version of the plugin contracts supports: semantic versioning, as a plugin records the version of
/// Naqel.Abstractions it's built against, the oldest it needs.
/// </summary>
public sealed class PluginContractTests
{
    [Theory]
    [InlineData("1.4.2", true)] // the same
    [InlineData("1.4.0", true)] // an older patch
    [InlineData("1.0.0", true)] // an older minor version: what it uses is still there
    [InlineData("1.2.0-preview", true)] // a prerelease label doesn't count
    [InlineData("1.4", true)]
    [InlineData("1.4.3", false)] // newer: it may use a fix that isn't there
    [InlineData("1.5.0", false)] // newer: it may use what was added
    [InlineData("2.0.0", false)] // a newer major version: built for contracts this Naqel doesn't have
    [InlineData("0.9.0", false)] // an older major version: built for contracts that changed since
    [InlineData("", false)]
    [InlineData(null, false)]
    [InlineData("one", false)]
    [InlineData("1.4.2.0", false)]
    public void Plugins_of_the_same_major_version_and_no_newer_are_supported(string? builtAgainst, bool supported)
    {
        Assert.Equal(supported, PluginContract.Supports(builtAgainst, new Version(1, 4, 2)));
    }

    [Fact]
    public void The_contracts_version_is_naqel_abstractions_own()
    {
        Assert.Equal(typeof(PluginContract).Assembly.GetName().Version!.ToString(3), PluginContract.Version.ToString());
        Assert.True(PluginContract.Supports(PluginContract.Version.ToString()));
    }
}
