using System.Collections.Concurrent;
using Naqel.Core.Tests.Fakes;

namespace Naqel.Manager.Tests.Fakes;

/// <summary>
/// Uploads to every <c>https:</c> link, as Naqel's HTTP plugin does, and keeps what goes there in memory.
/// </summary>
public sealed class UploadLinks : ITargetResolver
{
    /// <summary>What was uploaded, by where.</summary>
    public ConcurrentDictionary<Uri, MemoryTarget> Uploads { get; } = new();

    public bool CanResolve(Uri destination) => destination.Scheme == Uri.UriSchemeHttps;

    public ValueTask<ITransferTarget> ResolveAsync(Uri destination, string relativePath, SourceInfo? info, ResolveContext context, CancellationToken cancellationToken) =>
        new(Uploads.GetOrAdd(new Uri(destination, relativePath), _ => new MemoryTarget { Capabilities = new TargetCapabilities() }));
}
