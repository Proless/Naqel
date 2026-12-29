namespace Naqel.Data;

/// <summary>
/// Naqel's data folder, which holds what only its user may read, such as the key its secrets are encrypted with.
/// </summary>
public static class DataFolder
{
    private const UnixFileMode Everyone = UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute;

    /// <summary>
    /// Makes the data folder where there's none, on Linux for Naqel's user alone; on Windows it's as private as the folder it's
    /// in, the user's own. One that's there and is Naqel's, or empty, is closed to other users, but what its group may do, which
    /// someone may have chosen, stays. One that belongs to another user is left as it is.
    /// </summary>
    public static void Create(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(path);
            return;
        }
        if (!Directory.Exists(path))
        {
            Directory.CreateDirectory(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            return;
        }
        try
        {
            var mode = File.GetUnixFileMode(path);
            if ((mode & Everyone) != 0 && (File.Exists(Path.Combine(path, NaqelDatabase.FileName)) || !Directory.EnumerateFileSystemEntries(path).Any()))
            {
                File.SetUnixFileMode(path, mode & ~Everyone);
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            // Another user's, such as a folder given to a container
        }
    }
}
