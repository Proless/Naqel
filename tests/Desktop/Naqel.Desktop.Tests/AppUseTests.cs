using Naqel.Contracts;
using Naqel.Desktop.Connections;

namespace Naqel.Desktop.Tests;

/// <summary>
/// How the app is used, with this computer's Naqel or with only servers: what the user chose, who still has to, and that this
/// computer's transfers outlast a time without it.
/// </summary>
public sealed class AppUseTests : IDisposable
{
    private readonly string _data = Path.Combine(Path.GetTempPath(), "NaqelAppUseTests", Guid.NewGuid().ToString("N"));

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        try
        {
            Directory.Delete(_data, recursive: true);
        }
        catch (IOException)
        {
            // SQLite may still be letting go of the database
        }
    }

    [Fact]
    public void Who_starts_anew_has_yet_to_choose_and_the_choice_is_kept()
    {
        Assert.Null(new AppUse(_data).OnlyServers);
        Assert.False(Directory.Exists(_data));

        new AppUse(_data).Choose(onlyServers: true);
        Assert.True(new AppUse(_data).OnlyServers);
        new AppUse(_data).Choose(onlyServers: false);
        Assert.False(new AppUse(_data).OnlyServers);
        Assert.Equal([AppUse.FileName], Directory.GetFiles(_data).Select(Path.GetFileName));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("{}")]
    [InlineData("null")]
    [InlineData("""{"onlyServers":"maybe"}""")]
    public void A_choice_that_cant_be_read_is_none(string kept)
    {
        Directory.CreateDirectory(_data);
        File.WriteAllText(Path.Combine(_data, AppUse.FileName), kept);
        Assert.Null(new AppUse(_data).OnlyServers);
    }

    [Fact]
    public async Task Who_has_used_naqel_here_isnt_asked_and_finds_the_transfers_again_after_a_time_with_only_servers()
    {
        var files = new ServerFiles(new TaskCompletionSource<ServerConnector>().Task);
        var web = Directory.CreateDirectory(Path.Combine(_data, "web")).FullName;
        string id;
        await using (var before = await ThisComputer.StartAsync(_data, files, web, Token))
        {
            Assert.StartsWith(before.Page.Address.AbsoluteUri, before.Page.SignIn().AbsoluteUri, StringComparison.Ordinal);
            id = (await before.Naqel.Transfers.AddAsync(new AddTransferRequest(new Uri(Path.Combine(_data, "gone.txt"))) { Destination = new Uri(_data + Path.DirectorySeparatorChar) }, Token)).Id;
            await before.StopServingAsync();
        }
        Assert.False(new AppUse(_data).OnlyServers);

        new AppUse(_data).Choose(onlyServers: true);
        Assert.True(new AppUse(_data).OnlyServers);

        new AppUse(_data).Choose(onlyServers: false);
        await using var after = await ThisComputer.StartAsync(_data, files, web, Token);
        Assert.Equal(id, Assert.Single(await after.Naqel.Transfers.ListAsync(Token)).Id);
        await after.StopServingAsync();
    }
}
