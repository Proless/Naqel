using System;

namespace Naqel;

/// <summary>
/// When a source was last changed, for the file written from it.
/// </summary>
internal static class ModifiedTime
{
    /// <summary>The time, or <c>null</c> where it's unknown, or before any file's, as a server without a clock says.</summary>
    public static DateTimeOffset? Of(SourceInfo source) => source.LastModified is { } modified && modified > DateTimeOffset.UnixEpoch ? modified : null;
}
