using Naqel.Data;

namespace Naqel.Desktop;

/// <summary>
/// Keeps a second Naqel from running on the same data folder, which would run the same transfers twice: a file in the
/// folder that only one process can hold open. The system lets it go when the process ends, however it ends.
/// </summary>
internal sealed class DataLock : IDisposable
{
    private readonly FileStream _file;

    private DataLock(FileStream file)
    {
        _file = file;
    }

    /// <summary>
    /// Takes the lock on <paramref name="dataDirectory"/>, or returns <c>null</c> when another Naqel holds it.
    /// </summary>
    public static DataLock? TryTake(string dataDirectory)
    {
        DataFolder.Create(dataDirectory);
        try
        {
            return new DataLock(new FileStream(Path.Combine(dataDirectory, "naqel.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None));
        }
        catch (IOException)
        {
            return null;
        }
    }

    public void Dispose() => _file.Dispose();
}
