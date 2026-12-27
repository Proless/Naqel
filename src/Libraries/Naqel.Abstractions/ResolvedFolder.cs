using System;

namespace Naqel;

/// <summary>
/// A folder in the structure a reference stands for, so one with nothing in it isn't left out: whoever only transfers
/// content needn't know about it.
/// </summary>
public sealed class ResolvedFolder : Resolved
{
    /// <summary>
    /// A folder.
    /// </summary>
    /// <param name="path">Where it belongs, such as <c>album/covers</c></param>
    /// <exception cref="ArgumentException"><paramref name="path"/> is empty, or isn't a valid <see cref="RelativePath"/></exception>
    public ResolvedFolder(string path)
        : base(path ?? throw new ArgumentNullException(nameof(path)))
    {
        if (path.Length == 0)
        {
            throw new ArgumentException("A folder needs a path", nameof(path));
        }
    }
}
