using System;

namespace Naqel.Storage;

/// <summary>
/// A storage that's a folder of this computer, for what reads and writes files by their paths itself, such as another
/// program.
/// </summary>
public interface ILocalStorage
{
    /// <summary>
    /// The full path of <paramref name="path"/> in the storage, whether or not there's anything; of the storage's own folder
    /// for an empty one.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="path"/> isn't a relative path</exception>
    string LocalPathOf(string path);
}
