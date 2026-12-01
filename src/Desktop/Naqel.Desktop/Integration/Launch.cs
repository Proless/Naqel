using System.Text;

namespace Naqel.Desktop.Integration;

/// <summary>
/// How the system starts this Naqel: its program and the arguments before any of the system's own, such as the data
/// folder. Run through <c>dotnet Naqel.dll</c>, the program is dotnet and the first argument the app.
/// </summary>
internal sealed record Launch(string Program, IReadOnlyList<string> Arguments)
{
    public static Launch Current(IReadOnlyList<string> dataArguments)
    {
        var process = Environment.ProcessPath ?? throw new InvalidOperationException("The app's own program isn't known");
        var app = typeof(Launch).Assembly.Location;
        return Path.GetFileNameWithoutExtension(process).Equals("dotnet", StringComparison.OrdinalIgnoreCase) && app.Length > 0
            ? new Launch(process, [app, .. dataArguments])
            : new Launch(process, dataArguments);
    }

    /// <summary>A Windows command line: the program and arguments quoted, then <paramref name="extra"/> as written.</summary>
    public string WindowsCommand(params string[] extra) =>
        string.Join(' ', new[] { Program }.Concat(Arguments).Select(QuoteWindows).Concat(extra));

    /// <summary>A desktop entry's Exec line, quoted as its specification asks, then <paramref name="extra"/> as written.</summary>
    public string DesktopExec(params string[] extra) =>
        string.Join(' ', new[] { Program }.Concat(Arguments).Select(QuoteDesktopEntry).Concat(extra));

    private static string QuoteWindows(string argument) => $"\"{argument.Replace("\"", "\\\"", StringComparison.Ordinal)}\"";

    // In a desktop entry, a quoted argument escapes ", `, $ and \ with a backslash, and the file itself escapes the
    // backslash again; a % is doubled so it isn't taken for a field code
    private static string QuoteDesktopEntry(string argument)
    {
        var quoted = new StringBuilder("\"");
        foreach (var c in argument)
        {
            quoted.Append(c switch
            {
                '\\' => @"\\\\",
                '"' or '`' or '$' => @"\\" + c,
                '%' => "%%",
                _ => c.ToString()
            });
        }
        return quoted.Append('"').ToString();
    }
}
