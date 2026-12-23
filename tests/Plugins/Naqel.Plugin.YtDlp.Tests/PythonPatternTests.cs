namespace Naqel.Plugin.YtDlp.Tests;

/// <summary>
/// yt-dlp's patterns, Python's, read as Python does.
/// </summary>
public sealed class PythonPatternTests
{
    [Theory]
    // Groups by name, and what one matched again
    [InlineData(@"https?://(?P<host>a|b)\.test/(?P<id>\d+)", "http://b.test/12", true)]
    [InlineData(@"https?://(?P<host>a|b)\.test/(?P<id>\d+)", "http://c.test/12", false)]
    [InlineData(@"(?P<q>[ab])x(?P=q)$", "axa", true)]
    [InlineData(@"(?P<q>[ab])x(?P=q)$", "axb", false)]
    // From the link's start only
    [InlineData(@"b\.test", "https://b.test", false)]
    // At most so many, which .NET takes for text
    [InlineData(@"a(?:/[^/]+){,2}$", "a/b/c", true)]
    [InlineData(@"a(?:/[^/]+){,2}$", "a/b/c/d", false)]
    // Classes with what would be more outside them
    [InlineData(@"a/[^/?#]+$", "a/b", true)]
    [InlineData(@"a/[^/?#]+$", "a/b#c", false)]
    [InlineData(@"[]a[]+$", "]a[", true)]
    [InlineData(@"[^]]+$", "a]", false)]
    [InlineData(@"[\w\-\_]+$", "a-_", true)]
    // Escapes .NET hasn't, and the very end
    [InlineData(@"a\_b\Z", "a_b", true)]
    [InlineData(@"\é", "é", true)]
    // Flags for all of it, or for a part
    [InlineData(@"(?i)HTTP://A\.test", "http://a.TEST", true)]
    [InlineData(@"(?i:A)b", "ab", true)]
    [InlineData(@"(?i:A)b", "aB", false)]
    [InlineData(@"(?u)a", "a", true)]
    // Whether a group matched
    [InlineData(@"(?P<c>c/)?(?(c)\d+|[a-z]+)$", "c/12", true)]
    [InlineData(@"(?P<c>c/)?(?(c)\d+|[a-z]+)$", "c/ab", false)]
    [InlineData(@"a(?#a comment (with one)b", "ab", true)]
    public void A_pattern_matches_what_it_does_in_python(string pattern, string link, bool matches)
    {
        Assert.Equal(matches, PythonPattern.ToRegex(pattern).IsMatch(link));
    }

    [Theory]
    [InlineData("https://www.a.test/channel/xyz", true)]
    [InlineData("https://a.test/xyz", true)]
    [InlineData("https://a.test/watch", false)]
    [InlineData("https://a.test/x y", true)]
    [InlineData("https://a.test/#x", false)]
    public void A_pattern_over_several_lines_is_read_without_its_spaces_and_comments(string link, bool matches)
    {
        // As yt-dlp's for YouTube's channels, whose class with a # and comment to the end of a line .NET read otherwise
        const string Pattern = """
            (?x:
                https?://(?:www\.)?a\.test/   # The site (or its www)
                (?:
                    (?P<kind>channel|c)/|
                    (?!(?:watch|feed)\b)  # Direct links
                )
                (?P<id>[^/?\#&]+)
            )
            """;

        Assert.Equal(matches, PythonPattern.ToRegex(Pattern).IsMatch(link));
        Assert.Equal(matches, PythonPattern.ToRegex(Pattern.Replace("(?x:", "(?x)", StringComparison.Ordinal)[..^1]).IsMatch(link));
        Assert.DoesNotContain(' ', PythonPattern.Translate(Pattern));
        // Spaces count again outside the group that says they don't
        Assert.Matches(PythonPattern.ToRegex("(?x: a b ) c"), "ab c");
    }

    [Theory]
    [InlineData("[a-z")]
    [InlineData("(?P=a")]
    [InlineData("(a")]
    public void One_that_isnt_whole_is_refused(string pattern)
    {
        Assert.ThrowsAny<ArgumentException>(() => PythonPattern.ToRegex(pattern));
    }
}
