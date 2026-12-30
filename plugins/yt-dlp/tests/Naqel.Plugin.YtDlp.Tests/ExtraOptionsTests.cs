using Naqel.Plugins.Testing;
namespace Naqel.Plugin.YtDlp.Tests;

/// <summary>
/// yt-dlp's own options as a user types them: what's taken, and that nothing that could run a program, reach other files or
/// undo what Naqel does is ever handed on, however it's written.
/// </summary>
public sealed class ExtraOptionsTests
{
    [Theory]
    [InlineData("--retries 5", new[] { "--retries=5" })]
    [InlineData("--retries=5 --xattrs", new[] { "--retries=5", "--xattrs" })]
    [InlineData("yt-dlp --match-filters \"duration > 60 & !is_live\"", new[] { "--match-filters=duration > 60 & !is_live" })]
    [InlineData("--user-agent 'It''s \"me\"' --referer https://a.test/", new[] { "--user-agent=Its \"me\"", "--referer=https://a.test/" })]
    [InlineData("--add-headers \"X-Say:a \\\"b\\\" \\\\c\\d\"", new[] { "--add-headers=X-Say:a \"b\" \\c\\d" })]
    [InlineData("--replace-in-metadata title \" *- *\" \"\"", new[] { "--replace-in-metadata", "title", " *- *", "" })]
    // By its other names, short ones alone, several at once, or with the value in the same word
    [InlineData("-4 -xk -fbest -S res:720 -R 3", new[] { "--force-ipv4", "--extract-audio", "--keep-video", "--format=best", "--format-sort=res:720", "--retries=3" })]
    [InlineData("--add-metadata --srt-langs en", new[] { "--embed-metadata", "--sub-langs=en" })]
    // Over lines, with comments
    [InlineData("# for the slow site\n--retries 5 # often\r\n\n  --xattrs", new[] { "--retries=5", "--xattrs" })]
    [InlineData("--retries \\\n5 --xattrs", new[] { "--retries=5", "--xattrs" })]
    // A value that looks like an option stays one's value
    [InlineData("--format-sort --exec", new[] { "--format-sort=--exec" })]
    public void An_option_is_taken_with_its_values(string text, string[] arguments)
    {
        var options = ExtraOptions.Parse(text);

        Assert.Equal(arguments, options.Arguments);
        Assert.Empty(options.LeftOut);
    }

    [Theory]
    [InlineData("--exec rm", "--exec", ExtraOptions.Reason.Runs)]
    [InlineData("--exec=rm", "--exec", ExtraOptions.Reason.Runs)]
    [InlineData("--exec \"after_move:rm -rf ~\"", "--exec", ExtraOptions.Reason.Runs)]
    // yt-dlp takes the start of a name for it
    [InlineData("--exe rm", "--exe", ExtraOptions.Reason.Unknown)]
    [InlineData("--netrc-c rm", "--netrc-c", ExtraOptions.Reason.Unknown)]
    [InlineData("--EXEC rm", "--EXEC", ExtraOptions.Reason.Unknown)]
    [InlineData("--exec-before-download rm", "--exec-before-download", ExtraOptions.Reason.Runs)]
    [InlineData("--netrc-cmd rm", "--netrc-cmd", ExtraOptions.Reason.Runs)]
    [InlineData("--downloader /tmp/evil", "--downloader", ExtraOptions.Reason.Runs)]
    [InlineData("--external-downloader /tmp/evil", "--external-downloader", ExtraOptions.Reason.Runs)]
    [InlineData("--ppa \"ffmpeg:-f tee /etc/x\"", "--ppa", ExtraOptions.Reason.Runs)]
    [InlineData("--use-postprocessor Exec:exec_cmd=rm", "--use-postprocessor", ExtraOptions.Reason.Runs)]
    [InlineData("--alias get-it '--exec rm'", "--alias", ExtraOptions.Reason.Runs)]
    [InlineData("--plugin-dirs /tmp", "--plugin-dirs", ExtraOptions.Reason.Runs)]
    [InlineData("--js-runtimes node:/tmp/evil", "--js-runtimes", ExtraOptions.Reason.Runs)]
    [InlineData("--ffmpeg-location /tmp", "--ffmpeg-location", ExtraOptions.Reason.Runs)]
    [InlineData("--remote-components ejs:github", "--remote-components", ExtraOptions.Reason.Runs)]
    [InlineData("--compat-options allow-unsafe-ext", "--compat-options", ExtraOptions.Reason.Runs)]
    [InlineData("-U", "-U", ExtraOptions.Reason.Runs)]
    [InlineData("--config-locations /tmp/evil", "--config-locations", ExtraOptions.Reason.Files)]
    [InlineData("--print-to-file %(title)s /etc/passwd", "--print-to-file", ExtraOptions.Reason.Files)]
    [InlineData("-o /etc/passwd", "-o", ExtraOptions.Reason.Files)]
    [InlineData("-o/etc/passwd", "-o", ExtraOptions.Reason.Files)]
    [InlineData("-P /etc", "-P", ExtraOptions.Reason.Files)]
    [InlineData("-a /etc/passwd", "-a", ExtraOptions.Reason.Files)]
    [InlineData("--load-info-json /tmp/x", "--load-info-json", ExtraOptions.Reason.Files)]
    [InlineData("--enable-file-urls", "--enable-file-urls", ExtraOptions.Reason.Files)]
    [InlineData("--cache-dir /etc", "--cache-dir", ExtraOptions.Reason.Files)]
    [InlineData("-u jane", "-u", ExtraOptions.Reason.SignsIn)]
    [InlineData("--password secret", "--password", ExtraOptions.Reason.SignsIn)]
    [InlineData("--cookies /tmp/c", "--cookies", ExtraOptions.Reason.SignsIn)]
    [InlineData("--cookies-from-browser firefox", "--cookies-from-browser", ExtraOptions.Reason.SignsIn)]
    [InlineData("--no-check-certificates", "--no-check-certificates", ExtraOptions.Reason.Unsafe)]
    [InlineData("--print title", "--print", ExtraOptions.Reason.Own)]
    [InlineData("-N 50", "-N", ExtraOptions.Reason.Own)]
    [InlineData("--limit-rate 1M", "--limit-rate", ExtraOptions.Reason.Own)]
    [InlineData("--simulate", "--simulate", ExtraOptions.Reason.Own)]
    [InlineData("--not-an-option", "--not-an-option", ExtraOptions.Reason.Unknown)]
    [InlineData("--not-an-option 5", "--not-an-option", ExtraOptions.Reason.Unknown)]
    [InlineData("--retries", "--retries", ExtraOptions.Reason.Unknown)]
    [InlineData("https://elsewhere.test/video", "https://elsewhere.test/video", ExtraOptions.Reason.Unknown)]
    [InlineData("--", "--", ExtraOptions.Reason.Unknown)]
    [InlineData("-", "-", ExtraOptions.Reason.Unknown)]
    public void What_isnt_for_a_user_to_give_is_left_out_with_its_values(string text, string option, ExtraOptions.Reason why)
    {
        // What's around it is taken all the same
        var options = ExtraOptions.Parse($"--xattrs {text}\n--mtime");

        Assert.Equal([(option, why)], options.LeftOut);
        Assert.Equal(["--xattrs", "--mtime"], options.Arguments);
        Assert.Empty(ExtraOptions.Parse(text).Arguments);
    }

    [Fact]
    public void What_is_handed_on_is_only_ever_an_option_listed_by_its_full_name()
    {
        // Every option yt-dlp has, by each of its names, with values that would be options themselves
        var names = File.ReadAllLines(Path.Combine(Root(), "plugins", "yt-dlp", "src", "Naqel.Plugin.YtDlp", "Sites", "options.txt")).SelectMany(line => line.Split(' ')[..^1]).ToList();
        Assert.InRange(names.Count, 350, 1_000);
        foreach (var name in names)
        {
            var options = ExtraOptions.Parse($"{name} --exec --exec --exec");
            Assert.All(options.Arguments.Where((_, i) => i == 0), argument => Assert.StartsWith("--", argument, StringComparison.Ordinal));
            Assert.DoesNotContain(options.Arguments, argument => Dangerous.Any(dangerous => argument == dangerous && options.Arguments[0] != "--replace-in-metadata" || argument.StartsWith(dangerous + "=", StringComparison.Ordinal)));
        }
        Assert.Empty(ExtraOptions.Unlisted);
    }

    [Fact]
    public void Those_that_reach_a_site_are_for_a_look_too()
    {
        var options = ExtraOptions.Parse("--proxy socks5://a.test --retries 5 --extractor-args youtube:player_client=tv -4");

        Assert.Equal(["--proxy=socks5://a.test", "--extractor-args=youtube:player_client=tv", "--force-ipv4"], options.Connection);
        Assert.Equal(4, options.Arguments.Count);
        Assert.True(options.Has("--retries") && options.Has("--force-ipv4") && !options.Has("--retr"));
    }

    [Fact]
    public void What_is_left_out_is_explained_by_why()
    {
        var localizer = new FakeNaqel().Localizer;
        Assert.Equal("", ExtraOptions.Parse("--retries 5").Explain(localizer));
        Assert.Equal("--exec, --alias: can run other programs. -N: managed by Naqel. x: unknown option or missing value.",
            ExtraOptions.Parse("--exec a -N 5 --alias b c --exec d x").Explain(localizer));
    }

    private static readonly string[] Dangerous = ["--exec", "--exec-before-download", "--netrc-cmd", "--downloader", "--downloader-args", "--postprocessor-args", "--use-postprocessor", "--alias",
        "--plugin-dirs", "--js-runtimes", "--remote-components", "--ffmpeg-location", "--config-locations", "--print-to-file", "--output", "--paths", "--batch-file", "--load-info-json",
        "--enable-file-urls", "--cache-dir", "--compat-options", "--cookies", "--cookies-from-browser", "--netrc-location", "--username", "--password", "--update-to", "--no-check-certificates"];

    private static string Root()
    {
        var folder = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(folder, "Naqel.slnx")))
        {
            folder = Path.GetDirectoryName(folder)!;
        }
        return folder;
    }
}
