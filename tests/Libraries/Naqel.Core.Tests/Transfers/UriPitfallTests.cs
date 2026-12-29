using Naqel.Files;

namespace Naqel.Core.Tests.Transfers;

/// <summary>
/// How <see cref="Uri"/> treats references, which every resolver relies on. The design doc's advice for resolver
/// authors rests on these, so they're checked on every runtime the tests run on.
/// </summary>
public sealed class UriPitfallTests : IDisposable
{
    private readonly TempDirectory _temp = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => _temp.Dispose();

    [Theory]
    [InlineData("a#b.txt")]
    [InlineData("100%.txt")]
    [InlineData("a%20b.txt")]
    [InlineData("a b.txt")]
    public async Task A_file_name_with_characters_uris_treat_specially_resolves_to_that_file(string name)
    {
        var path = _temp.File(name);
        File.WriteAllBytes(path, [1, 2, 3]);

        var reference = new Uri(path);
        var all = new List<ResolvedSource>();
        await foreach (var item in Resolve.SourcesAsync(reference, [new FileSourceResolver()], cancellationToken: Token))
        {
            all.Add(item);
        }

        Assert.Equal(name, Assert.Single(all).Info!.Name);
        Assert.Equal(3, (await all[0].Source.GetInfoAsync(Token)).Length);
    }
}
