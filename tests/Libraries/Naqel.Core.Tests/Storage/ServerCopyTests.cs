extern alias smb;

using System.Net;
using Naqel.Core.Tests.Fakes;
using Naqel.Files;
using Naqel.Http;
using Naqel.Storage;
using Naqel.WebDav;
using smb::Naqel.Smb;

namespace Naqel.Core.Tests.Storage;

/// <summary>
/// Copies a server, or the system, makes by itself (<see cref="ICopyingTarget"/>), and what happens where it can't, breaks off
/// or takes long: the file is there whole all the same, and whoever asked for it needn't know.
/// </summary>
public sealed class ServerCopyTests
{
    private static readonly byte[] Big = [.. Enumerable.Range(0, 1_000_000).Select(i => (byte)(i * 7 + i / 251))];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static async Task<TransferBuilder> FromToAsync(IStorage from, IStorage to) =>
        Transfer.From(from.OpenRead((await from.GetAsync("a.bin", Token))!)).To(to.OpenWrite("copy.bin", WriteMode.Overwrite, null)).WithRetry(new RetryPolicy { InitialDelay = TimeSpan.Zero });

    private static SmbStorage Share(FakeSmbServer server, string share = "media", string user = "me", string host = "nas.local") =>
        new(new SmbOptions(host, share, user, "secret"), server.ConnectAsync) { FlushInterval = TimeSpan.Zero };

    private static WebDavStorage Dav(HttpClient client, string? credentials = null, string folder = "") => new(new Uri(FakeWebDavServer.Root, folder),
        new HttpTransport(client) { ConfigureRequest = credentials == null ? null : HttpTransport.BasicAuthentication(credentials.Split(':')[0], credentials.Split(':')[1]) });

    private static int Count(FakeWebDavServer server, string method) => server.Requests.Count(request => request.StartsWith(method + " ", StringComparison.Ordinal));

    [Theory]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.MethodNotAllowed)]
    [InlineData(HttpStatusCode.GatewayTimeout)]
    public async Task What_a_webdav_server_doesnt_copy_goes_through_naqel(HttpStatusCode answer)
    {
        using var server = new FakeWebDavServer { RefusesCopies = answer };
        server.AddFile("a.bin", Big);
        using var client = server.CreateClient();
        var storage = Dav(client);

        var result = await (await FromToAsync(storage, storage)).RunAsync(cancellationToken: Token);

        Assert.NotEqual(SingleConnectionReason.CopiedByTarget, result.SingleConnectionReason);
        Assert.Equal((Big.Length, 1, 1), (result.Transferred, Count(server, "COPY"), Count(server, "PUT")));
        Assert.Equal(["a.bin", "copy.bin"], server.Paths());
        Assert.Equal(Big, server.ContentOf("copy.bin"));
    }

    [Fact]
    public async Task A_copy_the_server_may_still_be_making_is_left_and_another_file_written()
    {
        // Such as a proxy in front of it gives up, while the server goes on
        using var server = new FakeWebDavServer();
        server.AddFile("a.bin", Big);
        using var client = server.CreateClient();
        server.BeforeCopied = _ => throw new HttpRequestException("The connection was reset");
        var storage = Dav(client);

        await (await FromToAsync(storage, storage)).RunAsync(cancellationToken: Token);

        var written = server.Requests.Where(request => request.StartsWith("PUT ", StringComparison.Ordinal)).Select(request => request.Substring(4));
        var deleted = server.Requests.Where(request => request.StartsWith("DELETE ", StringComparison.Ordinal)).Select(request => request.Substring(7));
        Assert.NotEqual(Assert.Single(deleted), Assert.Single(written));
        Assert.Equal(["a.bin", "copy.bin"], server.Paths());
    }

    [Theory]
    [InlineData("me:secret", true)]
    [InlineData("you:secret", false)]
    [InlineData(null, false)]
    public async Task A_webdav_server_copies_only_between_folders_of_the_same_user(string? other, bool copies)
    {
        using var server = new FakeWebDavServer();
        server.AddFile("a.bin", Big);
        server.AddFolder("elsewhere");
        using var client = server.CreateClient();

        var result = await (await FromToAsync(Dav(client, other), Dav(client, "me:secret", "elsewhere/"))).RunAsync(cancellationToken: Token);

        Assert.Equal((copies, copies ? 1 : 0), (result.SingleConnectionReason == SingleConnectionReason.CopiedByTarget, Count(server, "COPY")));
        Assert.Equal(Big, server.ContentOf("elsewhere/copy.bin"));
    }

    [Fact]
    public async Task A_copy_that_takes_long_says_how_far_it_is_and_ends_when_its_cancelled()
    {
        using var server = new FakeWebDavServer();
        server.AddFile("a.bin", Big);
        using var client = server.CreateClient();
        server.BeforeCopied = token => Task.Delay(Timeout.Infinite, token);
        var storage = Dav(client);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await (await FromToAsync(storage, storage)).RunAsync(new Said(progress =>
        {
            if (progress.Transferred == Big.Length)
            {
                stop.Cancel();
            }
        }), stop.Token));

        Assert.Equal((1, 0), (Count(server, "COPY"), Count(server, "PUT")));
        Assert.Equal(["a.bin"], server.Paths());
    }

    [Theory]
    [InlineData("media", "me", "nas.local", true)]
    [InlineData("backup", "me", "NAS.local", true)]
    [InlineData("media", "you", "nas.local", false)]
    [InlineData("media", "me", "other.local", false)]
    public void An_smb_server_is_asked_only_for_what_the_same_user_has_on_it(string share, string user, string host, bool asked)
    {
        var server = new FakeSmbServer();
        using var from = Share(server, share, user, host);
        using var to = Share(server);

        var target = Assert.IsAssignableFrom<ICopyingTarget>(to.OpenWrite("copy.bin", WriteMode.Overwrite, null));

        Assert.Equal(asked, target.CanCopy(from.OpenRead(new StorageItem("a.bin", "a.bin", IsFolder: false))));
        Assert.False(target.CanCopy(new MemorySource(Big)));
    }

    [Fact]
    public async Task A_copy_that_breaks_off_goes_on_from_what_the_server_has_on_its_disk()
    {
        var server = new FakeSmbServer();
        server.AddFile("a.bin", Big);
        var breaks = new Queue<long>([300_000, 700_000]);
        server.AfterCopy = copied =>
        {
            if (breaks.Count > 0 && copied >= breaks.Peek())
            {
                breaks.Dequeue();
                server.Disconnect();
                throw new TransferException("The connection to the server failed", TransferErrorKind.Network, isTransient: true);
            }
        };
        using var from = Share(server, "backup");
        using var to = Share(server);

        var result = await (await FromToAsync(from, to)).RunAsync(cancellationToken: Token);

        Assert.Equal((SingleConnectionReason.CopiedByTarget, 2), (result.SingleConnectionReason, result.Retries));
        // Each time only what the one request copied that never was answered
        Assert.Equal(Big.Length + 2 * server.MostCopied, server.Copied);
        Assert.Equal(Big, server.FileAt("copy.bin"));
        Assert.All(server.SharesCopiedFrom, share => Assert.Equal("backup", share));
        Assert.Equal(0, server.OpenFiles);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(300_000)]
    public async Task What_an_smb_server_wont_copy_goes_through_naqel_from_where_it_stopped(int copies)
    {
        var server = new FakeSmbServer { Copies = copies > 0 };
        server.AddFile("a.bin", Big);
        server.AfterCopy = copied => server.Copies = copied < copies;
        using var storage = Share(server);

        var result = await (await FromToAsync(storage, storage)).RunAsync(cancellationToken: Token);

        Assert.NotEqual(SingleConnectionReason.CopiedByTarget, result.SingleConnectionReason);
        Assert.Equal((Big.Length, copies, 0), (result.Transferred, server.Copied, result.Retries));
        Assert.Equal(Big, server.FileAt("copy.bin"));
    }

    [Fact]
    public async Task A_copy_that_was_paused_goes_on_later()
    {
        var server = new FakeSmbServer();
        server.AddFile("a.bin", Big);
        using var storage = Share(server);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        server.AfterCopy = copied =>
        {
            if (copied == 400_000)
            {
                stop.Cancel();
            }
        };
        var paused = (await FromToAsync(storage, storage)).Build();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => paused.RunAsync(cancellationToken: stop.Token));

        var result = await (await FromToAsync(storage, storage)).ResumeFrom(paused.GetCheckpoint()!).RunAsync(cancellationToken: Token);

        Assert.Equal(SingleConnectionReason.CopiedByTarget, result.SingleConnectionReason);
        Assert.InRange(result.Resumed, 300_000, 400_000);
        Assert.Equal(Big.Length + 400_000 - result.Resumed, server.Copied);
        Assert.Equal(Big, server.FileAt("copy.bin"));
        Assert.Equal(["a.bin", "copy.bin"], server.Paths());
    }

    [Fact]
    public async Task A_file_that_changes_while_its_copied_is_read_again()
    {
        var server = new FakeSmbServer();
        server.AddFile("a.bin", Big);
        byte[] changed = [.. Enumerable.Reverse(Big)];
        server.AfterCopy = copied =>
        {
            if (copied == 500_000)
            {
                server.AddFile("a.bin", changed);
            }
        };
        using var storage = Share(server);

        await (await FromToAsync(storage, storage)).RunAsync(cancellationToken: Token);

        Assert.Equal(changed, server.FileAt("copy.bin"));
        Assert.Equal(["a.bin", "copy.bin"], server.Paths());
    }

    [Theory]
    [InlineData(0, 1, true)]
    [InlineData(1_000_000_000, 0, false)]
    public async Task A_limit_of_its_own_holds_as_the_content_passes_through_naqel(long own, long shared, bool copies)
    {
        using var server = new FakeWebDavServer();
        server.AddFile("a.bin", Big);
        using var client = server.CreateClient();
        var storage = Dav(client);

        await new TransferClient(sharedLimiter: new BandwidthLimiter(shared)).From(storage.OpenRead((await storage.GetAsync("a.bin", Token))!))
            .To(storage.OpenWrite("copy.bin", WriteMode.Overwrite, null)).WithMaxBytesPerSecond(own).RunAsync(cancellationToken: Token);

        Assert.Equal((copies ? 1 : 0, copies ? 0 : 1), (Count(server, "COPY"), Count(server, "PUT")));
        Assert.Equal(Big, server.ContentOf("copy.bin"));
    }

    [Fact]
    public async Task What_is_to_be_compared_passes_through_naqel()
    {
        var server = new FakeSmbServer();
        server.AddFile("a.bin", Big);
        using var storage = Share(server);

        var result = await (await FromToAsync(storage, storage)).WithReadBack().RunAsync(cancellationToken: Token);

        Assert.True(result.ReadBack);
        Assert.Equal(0, server.Copied);
    }

    [Fact]
    public async Task The_system_copies_a_file_of_this_computer_in_steps()
    {
        using var temp = new TempDirectory();
        // More than it copies in one go
        var content = new byte[40 * 1024 * 1024 + 17];
        new Random(5).NextBytes(content);
        File.WriteAllBytes(temp.File("a.bin"), content);
        var storage = new FileStorage(temp.Path);

        var result = await (await FromToAsync(storage, storage)).RunAsync(cancellationToken: Token);

        Assert.Equal(!OperatingSystem.IsWindows(), result.SingleConnectionReason == SingleConnectionReason.CopiedByTarget);
        Assert.True(content.AsSpan().SequenceEqual(File.ReadAllBytes(temp.File("copy.bin"))));
        Assert.Equal(2, Directory.GetFiles(temp.Path).Length);
    }

    private sealed class Said(Action<TransferProgress> say) : IProgress<TransferProgress>
    {
        public void Report(TransferProgress value) => say(value);
    }
}
