using System.Diagnostics;
using System.Text;

namespace Naqel.Plugin.YtDlp;

/// <summary>
/// Runs a program and hands over each line it writes, so tests can stand in for yt-dlp.
/// </summary>
public interface IToolRunner
{
    /// <summary>
    /// Runs <paramref name="program"/> until it exits, handing over each line of its output and of its errors as it comes.
    /// </summary>
    /// <param name="program">The program's path</param>
    /// <param name="arguments">Its arguments, each passed as it is</param>
    /// <param name="output">Gets each line it writes to its output</param>
    /// <param name="errors">Gets each line it writes to its errors</param>
    /// <param name="cancellationToken">Stops the program, and whatever it started</param>
    /// <returns>Its exit code</returns>
    Task<int> RunAsync(string program, IReadOnlyList<string> arguments, Action<string> output, Action<string> errors, CancellationToken cancellationToken);
}

/// <summary>
/// Runs programs as processes of their own, in UTF-8, as yt-dlp writes titles in any language.
/// </summary>
public sealed class ProcessToolRunner : IToolRunner
{
    /// <inheritdoc />
    public async Task<int> RunAsync(string program, IReadOnlyList<string> arguments, Action<string> output, Action<string> errors, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(program);
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(errors);
        var start = new ProcessStartInfo(program)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            CreateNoWindow = true
        };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }
        // yt-dlp is Python: in UTF-8 on every system, also where the console's code page is another
        start.Environment["PYTHONUTF8"] = "1";
        start.Environment["PYTHONIOENCODING"] = "utf-8";

        using var process = new Process { StartInfo = start, EnableRaisingEvents = true };
        process.OutputDataReceived += (_, e) =>
        {
            if (e.Data != null)
            {
                output(e.Data);
            }
        };
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data != null)
            {
                errors(e.Data);
            }
        };
        process.Start();
        process.StandardInput.Close();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        try
        {
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // yt-dlp's release builds start a process of their own, and ffmpeg may be running
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
                // It exited meanwhile
            }
            await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
            throw;
        }
        // The last lines are handed over once the streams end
        process.WaitForExit();
        return process.ExitCode;
    }
}
