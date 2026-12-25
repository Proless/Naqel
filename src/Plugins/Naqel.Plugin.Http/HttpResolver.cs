using Naqel.Http;
using Naqel.Plugins;

namespace Naqel.Plugin.Http;

/// <summary>
/// HTTP's sources and targets, with the plugin's settings as they are now: a transfer started after the user changed one
/// has it.
/// </summary>
internal sealed class HttpResolver : ISourceResolver, ITargetResolver
{
    private volatile Current _current;

    public HttpResolver(IPluginSettings settings)
    {
        _current = new Current(settings);
        settings.Changed += _ => _current = new Current(settings);
    }

    /// <inheritdoc cref="ISourceResolver.CanResolve"/>
    public bool CanResolve(Uri reference) => _current.Sources.CanResolve(reference);

    /// <inheritdoc />
    public IAsyncEnumerable<Resolved> ResolveAsync(Uri reference, ResolveContext context, CancellationToken cancellationToken) =>
        _current.Sources.ResolveAsync(reference, context, cancellationToken);

    /// <inheritdoc />
    bool ITargetResolver.CanResolve(Uri destination) => _current.Targets.CanResolve(destination);

    /// <inheritdoc />
    public ValueTask<ITransferTarget> ResolveAsync(Uri destination, string relativePath, SourceInfo? info, ResolveContext context, CancellationToken cancellationToken) =>
        _current.Targets.ResolveAsync(destination, relativePath, info, context, cancellationToken);

    private sealed class Current
    {
        public Current(IPluginSettings settings)
        {
            var transport = new HttpTransport(HttpTransport.Default.Client) { UserAgent = settings.GetValue(HttpPlugin.UserAgentSetting) };
            // Describing every link costs a request each; the engine describes a single file itself when it needs its name
            Sources = new HttpSourceResolver(transport, describe: false);
            Targets = new HttpTargetResolver(transport);
        }

        public HttpSourceResolver Sources { get; }

        public HttpTargetResolver Targets { get; }
    }
}
