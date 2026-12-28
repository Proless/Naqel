namespace Naqel.Plugin.RealDebrid;

/// <summary>Replaces a small file as a whole, so it's never half written.</summary>
internal static class WholeFile
{
    private const int MostTries = 10;

    // On Windows a file can't be replaced while another program has it open, such as a virus scanner, for a moment
    private static readonly TimeSpan BetweenTries = TimeSpan.FromMilliseconds(50);

    /// <summary>Has the file hold this and nothing else.</summary>
    /// <exception cref="IOException">It can't be written, also not a moment later</exception>
    /// <exception cref="UnauthorizedAccessException">It can't be written, also not a moment later</exception>
    public static void Replace(string path, string content)
    {
        for (var tries = 1; ; tries++)
        {
            try
            {
                File.WriteAllText(path + ".new", content);
                File.Move(path + ".new", path, overwrite: true);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && tries < MostTries)
            {
                Thread.Sleep(BetweenTries);
            }
        }
    }
}
