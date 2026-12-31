namespace Naqel.Plugins.Testing;

/// <summary>
/// The sources over HTTP in a test, which has the content of each link itself: nothing is asked of a server.
/// </summary>
public sealed class FakeHttpSources : IHttpSources
{
    private readonly Dictionary<Uri, byte[]> _contents = [];
    private readonly List<(Uri Link, HttpLinkOptions Options)> _asked = [];

    /// <summary>What the plugin asked for, in order.</summary>
    public IReadOnlyList<(Uri Link, HttpLinkOptions Options)> Asked => _asked;

    /// <summary>
    /// Has <paramref name="link"/> lead to <paramref name="content"/>. Any other link leads to nothing, which is found only
    /// once it's read, as with a server.
    /// </summary>
    public void Add(Uri link, byte[] content)
    {
        ArgumentNullException.ThrowIfNull(link);
        ArgumentNullException.ThrowIfNull(content);
        _contents[link] = content;
    }

    /// <inheritdoc />
    public ILinkedSource SourceOf(Uri link, HttpLinkOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(link);
        if (!link.IsAbsoluteUri || link.Scheme is not ("http" or "https"))
        {
            throw new ArgumentException($"{link} isn't an http or https link", nameof(link));
        }
        options ??= new HttpLinkOptions();
        _asked.Add((link, options));
        return new Source(this, link, options);
    }

    private sealed class Source(FakeHttpSources http, Uri link, HttpLinkOptions options) : ILinkedSource
    {
        public IReadOnlyList<SourceLink> Links => [new SourceLink(link, IsDirect: true)];

        private byte[] Content => http._contents.GetValueOrDefault(link)
            ?? throw new TransferException($"There's nothing at {link}", TransferErrorKind.NotFound, side: TransferSide.Source);

        public Task<SourceInfo> GetInfoAsync(CancellationToken cancellationToken) => Task.FromResult(Describe(Content));

        public Task<SourceRead> OpenReadAsync(ReadRequest request, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(request);
            var content = Content;
            var from = (int)request.Range.Start;
            var length = (int)(request.Range.Length ?? content.Length - from);
            return Task.FromResult(new SourceRead(new MemoryStream(content, from, length, writable: false), Describe(content)));
        }

        private SourceInfo Describe(byte[] content) => new()
        {
            Identity = options.Identity ?? link.AbsoluteUri,
            Name = options.Name ?? Path.GetFileName(Uri.UnescapeDataString(link.AbsolutePath)),
            Length = content.Length,
            SupportsRanges = true
        };
    }
}
