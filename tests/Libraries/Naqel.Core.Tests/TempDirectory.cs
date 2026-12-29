using Naqel.Storage;

namespace Naqel.Core.Tests;

/// <summary>
/// A unique temporary directory that is deleted on dispose.
/// </summary>
public sealed class TempDirectory : IDisposable
{
    public string Path { get; }

    /// <param name="folder">The folder it's made in; one of the tests' own in the system's for temporary files by default</param>
    public TempDirectory(string? folder = null)
    {
        Path = System.IO.Path.Combine(folder ?? System.IO.Path.Combine(System.IO.Path.GetTempPath(), "NaqelTests"), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string File(string name) => System.IO.Path.Combine(Path, name);

    /// <summary>
    /// The partial files of transfers that write the file at <paramref name="path"/>.
    /// </summary>
    public static IReadOnlyList<string> PartialsOf(string path) => Directory.Exists(System.IO.Path.GetDirectoryName(path))
        ? [.. Directory.GetFiles(System.IO.Path.GetDirectoryName(path)!).Where(file => StorageFileNames.IsPartialOf(System.IO.Path.GetFileName(file), System.IO.Path.GetFileName(path)))]
        : [];

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (IOException)
        {
            // A file may still be open on a failing test, don't hide the real failure
        }
    }
}
