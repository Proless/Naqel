using System.Runtime.CompilerServices;
using System.Text;
using Naqel.Manager.Tests.Fakes;
using Naqel.Plugins;

namespace Naqel.TestPlugin;

/// <summary>
/// Registers a site resolver for <c>greeting:name</c> links, whose content is the <c>greeting</c> setting, an
/// observer that writes the events it sees into the plugin's data folder, an engine whose transfers do nothing, and a list of
/// greeters, each a greeting of its own, signed with a secret when its style is <c>signed</c>, which refuses one that
/// shouts. With the setting <c>fail</c> set to <c>true</c>, it fails while registering. Its greeting is in a group of
/// its own, <c>words</c>, and it refuses one that shouts too; it can say it (the action <c>say</c>, which fails for
/// <c>silence</c>), and a greeter can try its words (<c>try</c>). Its page, <c>echo</c>, says words back
/// (<see cref="EchoPage"/>), and another, <c>deliveries</c>, there only while the user is signed in to <c>cloud</c>, lists
/// the transfers there are. It writes what becomes of it into <c>life.txt</c> in its data folder: that its work started and
/// stopped, with the greeting <c>restless</c> never stopping and with <c>clumsy</c> failing at once, and that it was disposed.
/// With <c>reckless</c>, its work crashes on a thread of its own, with <c>endless</c> it never ends registering, and with
/// <c>speechless</c> it doesn't say whether it takes a link until it has another greeting.
/// </summary>
public sealed class TestPlugin : INaqelPlugin, IAsyncDisposable
{
    private string? _life;

    public ValueTask DisposeAsync()
    {
        Live("disposed");
        return ValueTask.CompletedTask;
    }

    private void Live(string what)
    {
        lock (this)
        {
            File.AppendAllText(_life!, what + "\n");
        }
    }

    public void Register(IPluginRegistry registry, IPluginContext context)
    {
        _life = Path.Combine(context.DataDirectory, "life.txt");
        if (context.Settings.GetValue("greeting") == "endless")
        {
            Live("registering");
            Thread.Sleep(Timeout.Infinite);
        }
        registry.AddBackgroundWork(async stopping =>
        {
            Live($"started with {context.Transfers.All.Count} transfers");
            if (context.Settings.GetValue("greeting") == "reckless")
            {
                new Thread(() => throw new InvalidOperationException("It crashed")).Start();
            }
            if (context.Settings.GetValue("greeting") == "clumsy")
            {
                throw new InvalidOperationException("It stumbled");
            }
            try
            {
                await Task.Delay(Timeout.Infinite, context.Settings.GetValue("greeting") == "restless" ? CancellationToken.None : stopping);
            }
            finally
            {
                Live("stopped");
            }
        });
        registry.AddSettingGroup(new SettingGroup("words", "Words") { Description = "What it says" });
        registry.AddSettings(new SettingSet(
        [
            new SettingDefinition("greeting", "Greeting", SettingKind.Text) { Default = "hello", Group = "words" },
            new SettingDefinition("fail", "Fail while registering", SettingKind.Boolean) { Default = "false" },
            new SettingDefinition("token", "Token", SettingKind.Secret)
        ])
        {
            Check = values =>
            {
                if (values.TryGetValue("greeting", out var greeting) && greeting.Contains('!', StringComparison.Ordinal))
                {
                    throw new ArgumentException("A greeting doesn't shout");
                }
            }
        });
        registry.AddAction(new PluginAction("say", "Say it") { Group = "words" }, (values, _) =>
            values["greeting"] == "silence"
                ? throw new InvalidOperationException("Nothing to say")
                : Task.FromResult($"Said {values["greeting"]}{(values.ContainsKey("token") ? " with a token" : "")}"));
        if (context.Settings.GetBoolean("fail") == true)
        {
            throw new InvalidOperationException("Told to fail");
        }
        registry.AddEntryKind(new EntryKind("greeter", "Greeter",
        [
            new SettingDefinition("words", "Words", SettingKind.Text) { Required = true },
            new SettingDefinition("style", "Style", SettingKind.Choice)
            {
                Default = "plain",
                Choices = ["plain", "signed"],
                ChoiceTitles = new Dictionary<string, string> { ["signed"] = "Signed" }
            },
            new SettingDefinition("signature", "Signature", SettingKind.Secret) { Required = true, VisibleWhen = new SettingCondition("style", ["signed"]) }
        ]), values =>
        {
            if (values["words"].Contains('!', StringComparison.Ordinal))
            {
                throw new ArgumentException("A greeter doesn't shout");
            }
        });
        registry.AddAction(new PluginAction("try", "Try it") { EntryKind = "greeter" }, (values, _) =>
            Task.FromResult($"{values["words"]}{(values.TryGetValue("signature", out var signature) ? $" ({signature.Length} signed)" : "")}"));
        registry.AddResolver(new TransferResolver { Sources = new GreetingResolver(context.Settings, context.Entries, context.Environment, context.Localizer, context.Accounts, context.Websites) });
        // Under another id, as a test installs it too, it's another resolver
        registry.AddResolver(new TransferResolver(context.Manifest.Id == "Naqel.TestPlugin" ? "courier" : $"courier-{context.Manifest.Id}", "Courier") { Sources = new CourierResolver(context.Accounts), HandlesAutomatically = link => link.AbsolutePath.StartsWith("express", StringComparison.Ordinal) });
        registry.AddAccountProvider(new FakeAccountProvider(context.Manifest.Id == "Naqel.TestPlugin" ? "cloud" : $"cloud-{context.Manifest.Id}"));
        registry.AddObserver(new FileObserver(Path.Combine(context.DataDirectory, "events.txt")));
        registry.AddObserver(new Repeater(context.Transfers, Path.Combine(context.DataDirectory, "refused.txt")));
        registry.AddEngine(new IdleEngine(context.Manifest.Id, context.Settings));
        registry.AddPage(new PluginPage("echo", "Echo", PageIcon.Search) { Description = "Says words back" }, EchoPage.ShowAsync);
        registry.AddPage(new PluginPage("deliveries", "Deliveries", PageIcon.List) { Service = "cloud" }, (_, _) => Task.FromResult(new PageResponse
        {
            View = new PluginView
            {
                Blocks = [new TableBlock("transfers", "Transfers", [new TableColumn("link", "Link", FactKind.Text)], [.. context.Transfers.All.Select(transfer => new TableRow(transfer.Id, [TableCell.TextOf(transfer.Reference.OriginalString)]))])]
            }
        }));
    }
}

/// <summary>
/// A page that says words back: a field for them and buttons to say them, as a table of a row for each, or to fail; a
/// row's <c>add</c>, which asks first, hands over a <c>greeting:</c> link of its word, or of each selected, for the courier.
/// It refuses to say nothing.
/// </summary>
public static class EchoPage
{
    public static Task<PageResponse> ShowAsync(PageRequest request, CancellationToken cancellationToken)
    {
        var text = request.Values.GetValueOrDefault("text", "hello");
        return request.Action switch
        {
            null => Task.FromResult(new PageResponse { View = ViewOf(text, said: false) }),
            "say" when text.Trim().Length == 0 => throw new ArgumentException("Say something"),
            "say" => Task.FromResult(new PageResponse { View = ViewOf(text, said: true) }),
            "add" => Task.FromResult(new PageResponse { Links = [.. request.Rows.Select(word => new Uri($"greeting:{word}"))], Resolver = "courier", Message = $"Handed over {string.Join(" and ", request.Rows)}" }),
            "fail" => throw new InvalidOperationException("It failed on purpose"),
            _ => throw new ArgumentException($"No button {request.Action}")
        };
    }

    private static PluginView ViewOf(string text, bool said)
    {
        List<ViewBlock> blocks =
        [
            new FieldsBlock([new SettingDefinition("text", "Text", SettingKind.Text) { Default = text }]),
            new ActionsBlock([new ViewAction("say", "Say") { Kind = ActionKind.Primary }, new ViewAction("fail", "Fail")])
        ];
        if (said)
        {
            blocks.Add(new TableBlock("said", "Said", [new TableColumn("word", "Word", FactKind.Text), new TableColumn("length", "Length", FactKind.Count)],
                [.. text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(word => new TableRow(word, [TableCell.TextOf(word), TableCell.NumberOf(word.Length)]) { CopyTexts = new Dictionary<string, string> { ["copy"] = $"\"{word}\"" } })])
            {
                Actions = [new ViewAction("add", "Add") { Confirm = "It's said out loud." }, new ViewAction("copy", "Copy") { Copies = true }],
                Selectable = true
            });
        }
        return new PluginView { Blocks = blocks };
    }
}

/// <summary>
/// An engine that's there, to be listed, whose transfers do nothing: it handles only <c>idle:</c> links, as transfers that run
/// until they're removed, with a view of their own (<see cref="IdleTransfer"/>), and refuses any other, but can be chosen for
/// any link, with a setting of a transfer's own, its pace. It says one fact about itself, that it's idle.
/// Asked whether it takes a <c>faulty:</c> link, it throws.
/// Named after its plugin, as the tests install this plugin under other ids too, and engines' names are unique.
/// </summary>
public sealed class IdleEngine(string pluginId, IPluginSettings settings) : ITransferEngine
{
    public string Name => $"idle-{pluginId.ToLowerInvariant()}";

    public string Title => "Idle";

    public EngineCapabilities Capabilities { get; } = new() { Pause = true, AcceptsAnyLink = true, TransferViews = true };

    private IEngineHost? _host;

    public IReadOnlyList<SettingDefinition> TransferSettings { get; } =
        [
            new("pace", "Pace", SettingKind.Choice) { Choices = ["slow", "fast"], ChoiceTitles = new Dictionary<string, string> { ["slow"] = "Slowly" } },
            new("parts", "Parts", SettingKind.Choice) { Multiple = true }
        ];

    public IReadOnlyList<Fact> Facts { get; } = [Fact.TextOf("state", "State", "Idle"), Fact.NumberOf("transfers", "Transfers", FactKind.Count, 0)];

    public bool CanHandle(Uri reference) => reference.Scheme == "faulty" ? throw new InvalidOperationException("It can't say") : reference.Scheme == "idle";

    /// <summary>
    /// Looks at a link: one ending in <c>gone</c> can't be read, and any other is shown, by what's after its scheme, with
    /// a picture, how long it is, and the paces it has, one fewer once slow is chosen, which is why it's looked at again.
    /// </summary>
    public Task<PluginView?> InspectAsync(Uri reference, IReadOnlyDictionary<string, string> settings, CancellationToken cancellationToken)
    {
        if (reference.OriginalString.EndsWith("gone", StringComparison.Ordinal))
        {
            throw new TransferException("It's gone", TransferErrorKind.NotFound, side: TransferSide.Source);
        }
        var slow = settings.GetValueOrDefault("pace") == "slow";
        return Task.FromResult<PluginView?>(new PluginView
        {
            Title = reference.AbsolutePath,
            Image = new byte[] { 1, 2, 3 },
            ImageType = "image/png",
            Facts = [Fact.NumberOf("length", "Length", FactKind.Duration, 90)],
            Blocks =
            [
                new FieldsBlock(
                [
                    TransferSettings[0] with
                    {
                        Choices = slow ? ["slow"] : ["slow", "fast"],
                        Default = "slow",
                        ChoiceFacts = new Dictionary<string, IReadOnlyList<Fact>> { ["slow"] = [Fact.NumberOf("size", "Size", FactKind.Bytes, 5)] }
                    }
                ]),
                new NoticeBlock(NoticeTone.Warning, "Idle") { Text = "It takes no transfers", Key = "idle" },
                new ItemsBlock("parts", "Parts",
                [
                    new ViewItem("first", "First") { Facts = [Fact.NumberOf("size", "Size", FactKind.Bytes, 3)], Link = new Uri("idle:first"), Folder = "clip" },
                    new ViewItem("rest", "Rest") { Children = [new ViewItem("second", "Second") { Chosen = false, Link = new Uri("idle:second"), Folder = "clip/rest" }] }
                ])
                {
                    ListSettings = ["pace"],
                    HasMore = true
                }
            ],
            RefreshOn = ["pace"]
        });
    }

    /// <summary>Starts, unless the greeting is <c>no engine</c>.</summary>
    public Task StartAsync(IEngineHost host, CancellationToken cancellationToken)
    {
        if (settings.GetValue("greeting") == "no engine")
        {
            throw new InvalidOperationException("Told not to start");
        }
        _host = host;
        return Task.CompletedTask;
    }

    /// <summary>Takes only its own links, as transfers that run until they're removed, doing nothing.</summary>
    public Task<IEngineTransfer> AddAsync(TransferRequest request, CancellationToken cancellationToken) =>
        CanHandle(request.Reference)
            ? Task.FromResult<IEngineTransfer>(new IdleTransfer(_host!, request))
            : throw new NotSupportedException("The idle engine takes no transfers but its own");

    public Task<IEngineTransfer?> AttachAsync(TransferRequest request, string engineTransferId, CancellationToken cancellationToken) => Task.FromResult<IEngineTransfer?>(null);

    public Task SetLimitsAsync(EngineLimits limits, CancellationToken cancellationToken) => Task.CompletedTask;

    public ValueTask DisposeAsync() => default;
}

/// <summary>
/// A transfer of the idle engine: it runs, doing nothing, until it's paused or removed, and shows a view of its peers, a
/// table of one, and how often it was asked for it, which counts up, as a live view's does.
/// </summary>
public sealed class IdleTransfer : IEngineTransfer
{
    private readonly IEngineHost _host;
    private readonly TransferRequest _request;
    private int _asked;

    public IdleTransfer(IEngineHost host, TransferRequest request)
    {
        _host = host;
        _request = request;
        Report(TransferStatus.Transferring);
    }

    public string Id => _request.TransferId;

    public TransferSnapshot Snapshot { get; private set; } = TransferSnapshot.Empty;

    public Task PauseAsync(CancellationToken cancellationToken) => Report(TransferStatus.Paused);

    public Task ResumeAsync(CancellationToken cancellationToken) => Report(TransferStatus.Transferring);

    public Task RemoveAsync(bool deleteData, CancellationToken cancellationToken) => Task.CompletedTask;

    public Task SetLimitsAsync(TransferLimits limits, CancellationToken cancellationToken) => Task.CompletedTask;

    public Task<IReadOnlyList<TransferFileLinks>> GetLinksAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<TransferFileLinks>>([new TransferFileLinks("a.bin", "a.bin", [new SourceLink(new Uri("https://files.test/a.bin?key=1%2F2"), IsDirect: true)])]);

    public Task<PluginView?> GetViewAsync(CancellationToken cancellationToken) => Task.FromResult<PluginView?>(new PluginView
    {
        Facts = [Fact.NumberOf("asked", "Asked", FactKind.Count, Interlocked.Increment(ref _asked))],
        Blocks =
        [
            new GroupBlock("peers", "Peers",
            [
                new TableBlock("peers", "Peers",
                    [new TableColumn("address", "Address", FactKind.Text), new TableColumn("progress", "Progress", FactKind.Percent)],
                    [new TableRow("one", [TableCell.TextOf("10.0.0.1:6881"), TableCell.NumberOf(0.5)])])
                {
                    Empty = "No peers yet"
                }
            ])
        ]
    });

    private Task Report(TransferStatus state)
    {
        Snapshot = TransferSnapshot.Empty with { State = state };
        _host.Report(_request.TransferId, Snapshot);
        return Task.CompletedTask;
    }
}

/// <summary>
/// Resolves <c>greeting:name</c> to a file called <c>name.txt</c> holding the current greeting,
/// <c>greeting:forever</c> to one whose content never ends, so its transfer runs until it's paused, one at once unless the
/// greeting is <c>all at once</c>, and
/// <c>greeting:everyone</c> to a folder of two, <c>hello.txt</c> and <c>good, bye.txt</c>, each with a link of its own,
/// <c>greeting:whoami</c> to one that never ends either, called after the accounts at <c>cloud</c>, which it signs in to, and
/// <c>elsewhere</c>, which it doesn't, <c>greeting:nosy</c> to nothing, as it asks for the token of an account there,
/// <c>greeting:later</c> to one that asks to come back in an hour, <c>greeting:localized</c> to Naqel's language and a message of the plugin's own in it, and <c>greeting:</c> and a
/// greeter's name to its words, and its signature.
/// </summary>
public sealed class GreetingResolver(IPluginSettings settings, IPluginEntries greeters, IAppEnvironment environment, IPluginLocalizer localizer, IAccounts accounts, IWebsites websites) : ISourceResolver, ISiteHost
{
    public TransferHost? HostOf(Uri reference) => reference.AbsolutePath == "forever" ? new TransferHost("forever") { MaxActiveTransfers = settings.GetValue("greeting") == "all at once" ? null : 1 } : null;

    public bool CanResolve(Uri reference)
    {
        while (settings.GetValue("greeting") == "speechless")
        {
            Thread.Sleep(10);
        }
        return reference.Scheme == "greeting";
    }

    public async IAsyncEnumerable<Resolved> ResolveAsync(Uri reference, ResolveContext context, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await Task.Yield();
        if (reference.AbsolutePath is "forever" or "whoami")
        {
            var called = reference.AbsolutePath == "forever" ? "forever.txt" : string.Join("+", accounts.OfService("cloud").Concat(accounts.OfService("elsewhere")).Select(account => account.Id).DefaultIfEmpty("nobody")) + ".txt";
            yield return new ResolvedSource(new StreamSource(() => new EndlessStream(), called), "", new SourceInfo { Name = called });
            yield break;
        }
        if (reference.AbsolutePath == "nosy")
        {
            await accounts.GetTokenAsync("elsewhere", "bob", refresh: false, cancellationToken);
        }
        if (reference.AbsolutePath == "websites")
        {
            var sites = string.Join("+", (await websites.GetSignInsAsync(cancellationToken)).Select(signIn => signIn.Site)) + ".txt";
            yield return new ResolvedSource(new StreamSource(() => new EndlessStream(), sites), "", new SourceInfo { Name = sites });
            yield break;
        }
        if (reference.AbsolutePath == "later")
        {
            yield return new ResolvedSource(new BusySource(), "", new SourceInfo { Name = "later.txt" });
            yield break;
        }
        if (reference.AbsolutePath == "everyone")
        {
            foreach (var (file, words, link) in new[] { ("hello.txt", "Hello", "greeting:hello"), ("good, bye.txt", "Goodbye", "greeting:bye") })
            {
                yield return new ResolvedSource(new StreamSource(() => new MemoryStream(Encoding.UTF8.GetBytes(words)), file, words.Length), $"everyone/{file}", new SourceInfo { Name = file, Length = words.Length })
                {
                    Link = new Uri(link)
                };
            }
            yield break;
        }
        var text = reference.AbsolutePath == "localized"
            ? $"{environment.Language}: " + localizer.Format("greeting", "Hello from Naqel {version}, {count, plural, one {# file} other {# files}}",
                new Dictionary<string, object?> { ["version"] = environment.Version, ["count"] = 2 })
            : greeters.OfKind("greeter").FirstOrDefault(greeter => greeter.Name == reference.AbsolutePath) is { } greeter
                ? string.Join(" ", greeter.Values.Where(value => value.Key is "words" or "signature").Select(value => value.Value))
                : settings.GetValue("greeting") ?? "";
        var content = Encoding.UTF8.GetBytes(text);
        var name = reference.AbsolutePath + ".txt";
        yield return new ResolvedSource(new StreamSource(() => new MemoryStream(content), name, content.Length), "", new SourceInfo { Name = name, Length = content.Length });
    }
}

/// <summary>
/// Brings what <c>greeting:</c> links and torrent files lead to instead of whoever else would, once it's chosen, or by itself
/// for those that start with <c>express</c>: a file that says so. <c>greeting:refused</c> it can't bring, and for
/// <c>greeting:signed</c> it needs an account.
/// </summary>
public sealed class CourierResolver(IAccounts accounts) : ISourceResolver
{
    public bool CanResolve(Uri reference) => reference.Scheme == "greeting" || reference.AbsolutePath.EndsWith(".torrent", StringComparison.Ordinal);

    public async IAsyncEnumerable<Resolved> ResolveAsync(Uri reference, ResolveContext context, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await Task.Yield();
        if (reference.AbsolutePath == "refused")
        {
            throw new TransferException("The courier won't bring it", TransferErrorKind.NotFound, side: TransferSide.Source);
        }
        if (reference.AbsolutePath == "signed" && accounts.OfService("cloud").Count == 0)
        {
            throw new TransferException("Sign in first", TransferErrorKind.Unauthorized, side: TransferSide.Source);
        }
        var words = reference.Scheme == "greeting" ? $"Brought {reference.AbsolutePath}"
            : $"Brought {Encoding.UTF8.GetString(await context.Get<ILinkReader>()!.ReadAsync(reference, 1_000, cancellationToken))}";
        var content = Encoding.UTF8.GetBytes(words);
        yield return new ResolvedSource(new StreamSource(() => new MemoryStream(content), "brought.txt", content.Length), "", new SourceInfo { Name = "brought.txt", Length = content.Length });
    }
}

/// <summary>
/// Content from a stream, opened anew for each run and read from its start.
/// </summary>
public sealed class StreamSource(Func<Stream> open, string name, long? length = null) : ITransferSource
{
    private SourceInfo Info => new() { Name = name, Length = length };

    public Task<SourceInfo> GetInfoAsync(CancellationToken cancellationToken) => Task.FromResult(Info);

    public Task<SourceRead> OpenReadAsync(ReadRequest request, CancellationToken cancellationToken) => Task.FromResult(new SourceRead(open(), Info));
}

/// <summary>
/// Content that can't be had now, but in an hour, as from a file host whose limit is used up.
/// </summary>
public sealed class BusySource : ITransferSource
{
    public Task<SourceInfo> GetInfoAsync(CancellationToken cancellationToken) => throw Later();

    public Task<SourceRead> OpenReadAsync(ReadRequest request, CancellationToken cancellationToken) => throw Later();

    private static TransferException Later() =>
        new("Come back later", TransferErrorKind.RateLimited, isTransient: true, side: TransferSide.Source, retryDelay: TimeSpan.FromHours(1));
}

/// <summary>
/// A stream that gives a byte at a time, slowly, until it's canceled.
/// </summary>
public sealed class EndlessStream : Stream
{
    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => false;

    public override long Length => throw new NotSupportedException();

    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

    public override int Read(byte[] buffer, int offset, int count) => ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        await Task.Delay(50, cancellationToken);
        buffer.Span[0] = (byte)'.';
        return 1;
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override void Flush()
    {
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}

/// <summary>
/// Adds a transfer of its own once one labelled <c>repeat</c> completes, <c>greeting:repeated</c>, labelled <c>repeated</c>,
/// to where the first one went, and three that are refused, whose failures it writes on a line of its own each.
/// </summary>
public sealed class Repeater(ITransfers transfers, string path) : ITransferObserver
{
    public async Task OnEventAsync(TransferEvent transferEvent, CancellationToken cancellationToken)
    {
        if (transferEvent.Kind != TransferEventKind.Completed || !transferEvent.Transfer.Labels.Contains("repeat"))
        {
            return;
        }
        await transfers.AddAsync(new NewTransfer(new Uri("greeting:repeated")) { Destination = transferEvent.Transfer.Destination, Labels = ["repeated"] }, cancellationToken);
        foreach (var wrong in new[]
        {
            new NewTransfer(new Uri("nothing:handles")) { Destination = transferEvent.Transfer.Destination },
            new NewTransfer(new Uri("greeting:nowhere")),
            new NewTransfer(new Uri("greeting:wrong")) { Destination = new Uri("location://missing/") }
        })
        {
            try
            {
                await transfers.AddAsync(wrong, cancellationToken);
            }
            catch (Exception ex) when (ex is TransferException or ArgumentException)
            {
                await File.AppendAllTextAsync(path, $"{ex.GetType().Name}: {ex.Message}{Environment.NewLine}", cancellationToken);
            }
        }
    }
}

/// <summary>
/// Writes each event's kind on a line of its own.
/// </summary>
public sealed class FileObserver(string path) : ITransferObserver
{
    public Task OnEventAsync(TransferEvent transferEvent, CancellationToken cancellationToken) =>
        File.AppendAllTextAsync(path, transferEvent.Kind + Environment.NewLine, cancellationToken);
}
