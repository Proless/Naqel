using Naqel;
using Naqel.Plugins.Testing;

namespace PLUGIN_NAMESPACE.Tests;

public sealed class PluginTests : IAsyncDisposable
{
    private readonly FakeNaqel _naqel = new();

    public PluginTests() => _naqel.Register(new Plugin());

    public ValueTask DisposeAsync() => _naqel.DisposeAsync();

    private ISourceResolver Resolver => _naqel.Resolvers[0].Sources!;

    [Theory]
    [InlineData("https://github.com/acme/tools/blob/main/docs/a%20b.pdf", "https://github.com/acme/tools/raw/main/docs/a%20b.pdf")]
    [InlineData("https://github.com/acme/tools", "https://github.com/acme/tools/archive/HEAD.zip")]
    public async Task A_page_leads_to_what_it_shows(string page, string file)
    {
        var link = new Uri(page);

        Assert.True(Resolver.CanResolve(link));
        var found = await Resolver.ResolveAsync(link, ResolveContext.Default, TestContext.Current.CancellationToken).SingleAsync(TestContext.Current.CancellationToken);
        Assert.Equal(new Uri(file), Assert.IsType<ResolvedReference>(found).Next);
    }

    [Fact]
    public void Other_links_and_repositories_once_theyre_off_are_left_alone()
    {
        Assert.False(Resolver.CanResolve(new Uri("https://github.com/acme/tools/raw/main/a.pdf")));
        Assert.False(Resolver.CanResolve(new Uri("https://example.com/acme/tools")));

        _naqel.Settings[Plugin.RepositoriesSetting] = "false";

        Assert.False(Resolver.CanResolve(new Uri("https://github.com/acme/tools")));
    }

    [Fact]
    public void A_folder_is_refused_in_naqels_language()
    {
        _naqel.Environment.Language = "de";

        var refused = Assert.Throws<TransferException>(() => Resolver.ResolveAsync(new Uri("https://github.com/acme/tools/tree/main/docs"), ResolveContext.Default, TestContext.Current.CancellationToken));

        Assert.StartsWith("GitHub kann keinen Ordner herunterladen", refused.Message);
    }

    [Fact]
    public void Every_text_is_translated() =>
        Assert.Empty(_naqel.FindTranslationProblems(["de"], new PluginTexts
        {
            Messages = new Dictionary<string, string> { ["folder"] = "GitHub can't download a folder. Use the link to the repository or to a file." }
        }));
}
