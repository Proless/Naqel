using System.Runtime.CompilerServices;
using System.Text;
using Naqel.Plugins;
using Naqel.Streams;

namespace Naqel.TestPlugin;

/// <summary>
/// Registers a site resolver for <c>greeting:name</c> links, whose content is the <c>greeting</c> setting, an
/// observer that writes the events it sees into the plugin's data folder, an engine that takes no jobs, and a list of
/// greeters, each a greeting of its own, signed with a secret when its style is <c>signed</c>, which refuses one that
/// shouts. With the setting <c>fail</c> set to <c>true</c>, it fails while registering. Its greeting is in a group of
/// its own, <c>words</c>, and it refuses one that shouts too; it can say it (the action <c>say</c>, which fails for
/// <c>silence</c>), and a greeter can try its words (<c>try</c>).
/// </summary>
public sealed class TestPlugin : INaqelPlugin
{
    public void Register(IPluginRegistry registry, IPluginContext context)
    {
        registry.AddSettingGroup(new SettingGroup("words", "Words") { Description = "What it says" });
        registry.AddSettings(
        [
            new SettingDefinition("greeting", "Greeting", SettingKind.Text) { Default = "hello", Group = "words" },
            new SettingDefinition("fail", "Fail while registering", SettingKind.Boolean) { Default = "false" },
            new SettingDefinition("token", "Token", SettingKind.Secret)
        ], values =>
        {
            if (values.TryGetValue("greeting", out var greeting) && greeting.Contains('!', StringComparison.Ordinal))
            {
                throw new ArgumentException("A greeting doesn't shout");
            }
        });
        registry.AddAction(new PluginAction("say", "Say it") { Group = "words" }, (values, _) =>
            values["greeting"] == "silence"
                ? throw new InvalidOperationException("Nothing to say")
                : Task.FromResult($"Said {values["greeting"]}{(values.ContainsKey("token") ? " with a token" : "")}"));
        if (context.Settings.GetValue("fail") == "true")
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
            new SettingDefinition("signature", "Signature", SettingKind.Secret) { Required = true, ShownWhen = new SettingCondition("style", ["signed"]) }
        ]), values =>
        {
            if (values["words"].Contains('!', StringComparison.Ordinal))
            {
                throw new ArgumentException("A greeter doesn't shout");
            }
        });
        registry.AddAction(new PluginAction("try", "Try it") { EntryKind = "greeter" }, (values, _) =>
            Task.FromResult($"{values["words"]}{(values.TryGetValue("signature", out var signature) ? $" ({signature.Length} signed)" : "")}"));
        registry.AddSourceResolver(new GreetingResolver(context.Settings, context.Entries, context.Environment, context.Localizer), ResolverRole.Site);
        registry.AddObserver(new FileObserver(Path.Combine(context.DataDirectory, "events.txt")));
        registry.AddEngine(new IdleEngine(context.Manifest.Id));
    }
}

/// <summary>
/// An engine that's there, to be listed, and takes no jobs: it handles only <c>idle:</c> links, and refuses them, but
/// can be chosen for any link, with a setting of a job's own, its pace. It says one fact about itself, that it's idle.
/// Named after its plugin, as the tests install this plugin under other ids too, and engines' names are unique.
/// </summary>
public sealed class IdleEngine(string pluginId) : ITransferEngine
{
    public string Name => $"idle-{pluginId.ToLowerInvariant()}";

    public string Title => "Idle";

    public EngineCapabilities Capabilities { get; } = new() { Pause = true, AnyLink = true };

    public IReadOnlyList<SettingDefinition> JobSettings { get; } =
        [
            new("pace", "Pace", SettingKind.Choice) { Choices = ["slow", "fast"], ChoiceTitles = new Dictionary<string, string> { ["slow"] = "Slowly" } },
            new("parts", "Parts", SettingKind.Choice) { Multiple = true }
        ];

    public IReadOnlyList<EngineFact> Facts { get; } = [EngineFact.TextOf("state", "State", "Idle"), EngineFact.NumberOf("jobs", "Jobs", FactKind.Count, 0)];

    public bool CanHandle(Uri reference) => reference.Scheme == "idle";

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
            Facts = [EngineFact.NumberOf("length", "Length", FactKind.Duration, 90)],
            Blocks =
            [
                new FieldsBlock(
                [
                    JobSettings[0] with
                    {
                        Choices = slow ? ["slow"] : ["slow", "fast"],
                        Default = "slow",
                        ChoiceFacts = new Dictionary<string, IReadOnlyList<EngineFact>> { ["slow"] = [EngineFact.NumberOf("size", "Size", FactKind.Bytes, 5)] }
                    }
                ]),
                new NoticeBlock(NoticeTone.Warning, "Idle") { Text = "It takes no jobs", Key = "idle" },
                new ItemsBlock("parts", "Parts",
                [
                    new ViewItem("first", "First") { Facts = [EngineFact.NumberOf("size", "Size", FactKind.Bytes, 3)] },
                    new ViewItem("rest", "Rest") { Children = [new ViewItem("second", "Second") { Chosen = false }] }
                ])
            ],
            RefreshOn = ["pace"]
        });
    }

    public Task StartAsync(IEngineHost host, CancellationToken cancellationToken) => Task.CompletedTask;

    public Task<IEngineJob> AddAsync(JobRequest request, CancellationToken cancellationToken) => throw new NotSupportedException("The idle engine takes no jobs");

    public Task<IEngineJob?> AttachAsync(JobRequest request, string engineJobId, CancellationToken cancellationToken) => Task.FromResult<IEngineJob?>(null);

    public Task SetLimitsAsync(EngineLimits limits, CancellationToken cancellationToken) => Task.CompletedTask;

    public ValueTask DisposeAsync() => default;
}

/// <summary>
/// Resolves <c>greeting:name</c> to a file called <c>name.txt</c> holding the current greeting,
/// <c>greeting:forever</c> to one whose content never ends, so its job runs until it's paused, and
/// <c>greeting:localized</c> to Naqel's language and a message of the plugin's own in it, and <c>greeting:</c> and a
/// greeter's name to its words, and its signature.
/// </summary>
public sealed class GreetingResolver(IPluginSettings settings, IPluginEntries greeters, IAppEnvironment environment, IPluginLocalizer localizer) : ISourceResolver
{
    public bool CanResolve(Uri reference) => reference.Scheme == "greeting";

    public async IAsyncEnumerable<Resolved> ResolveAsync(Uri reference, ResolveContext context, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await Task.Yield();
        if (reference.AbsolutePath == "forever")
        {
            yield return new ResolvedSource(StreamSource.From(new EndlessStream(), "forever.txt"), "", new SourceInfo { Name = "forever.txt" });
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
        yield return new ResolvedSource(StreamSource.From(new MemoryStream(content), name, content.Length), "", new SourceInfo { Name = name, Length = content.Length });
    }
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
/// Writes each event's kind on a line of its own.
/// </summary>
public sealed class FileObserver(string path) : IJobObserver
{
    public Task OnEventAsync(JobEvent jobEvent, CancellationToken cancellationToken) =>
        File.AppendAllTextAsync(path, jobEvent.Kind + Environment.NewLine, cancellationToken);
}
