namespace Naqel.Storage;

/// <summary>
/// Options for one resolution by <see cref="StorageTargetResolver"/>, passed with <see cref="ResolveContext.With{T}"/>.
/// A value left <c>null</c> keeps the resolver's own setting.
/// </summary>
public sealed record StorageResolveOptions
{
    /// <summary>
    /// What a write does when a file is there already, instead of <see cref="StorageTargetResolver.Mode"/>.
    /// </summary>
    public WriteMode? Mode { get; init; }
}
