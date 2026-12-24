namespace Naqel.Core.Tests;

/// <summary>
/// Paths with what's known of a thing in them: what's put in names one file or folder, whatever it is.
/// </summary>
public sealed class PathPatternTests
{
    private static readonly Dictionary<string, string> Known = new(StringComparer.Ordinal)
    {
        ["channel"] = "The Channel",
        ["title"] = "AC/DC: live?",
        ["up"] = "..",
        ["empty"] = " "
    };

    [Theory]
    [InlineData("", "")]
    [InlineData("films/2026", "films/2026")]
    [InlineData("films/{channel}", "films/The Channel")]
    [InlineData("{channel}/{title}", "The Channel/AC_DC_ live_")]
    // Nothing known of a folder leaves it out, and of a part of one its separator
    [InlineData("films/{nothing}/new", "films/new")]
    [InlineData("{nothing} - {channel} ({empty})", "The Channel")]
    [InlineData("{nothing}", "")]
    // What's put in never leads out of its folder
    [InlineData("a/{up}/b", "a/b")]
    [InlineData("{up}{up}/b", "b")]
    public void What_is_known_is_put_in_as_names_every_system_takes(string pattern, string path)
    {
        var filled = PathPattern.Fill(pattern, name => Known.TryGetValue(name, out var value) ? value : null);

        Assert.Equal(path, filled);
        Assert.True(RelativePath.IsValid(filled));
    }

    [Theory]
    [InlineData("con", "_con")]
    [InlineData(".hidden", "hidden")]
    [InlineData("ends. ", "ends")]
    [InlineData("a\\b/c\n", "a_b_c_")]
    [InlineData("...", null)]
    public void A_name_is_made_one_every_system_takes(string name, string? safe) => Assert.Equal(safe, PathPattern.SafeName(name));

    [Fact]
    public void The_names_in_a_pattern_are_found_in_order() => Assert.Equal(["site", "x y"], PathPattern.NamesIn("a/{site}-{x y}/{"));
}
