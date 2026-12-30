namespace Naqel.Manager.Tests;

/// <summary>
/// The plugins people have, with the contracts as they are now: <c>build/check-released-plugins.py</c> gets them.
/// </summary>
public sealed class ReleasedPluginTests : IDisposable
{
    private readonly string _temp = Directory.CreateTempSubdirectory("naqel-released-").FullName;

    public void Dispose()
    {
        try
        {
            Directory.Delete(_temp, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A loaded plugin's assembly stays open until the process ends
        }
    }

    [Fact]
    public async Task Every_one_built_for_these_contracts_still_loads()
    {
        var released = Environment.GetEnvironmentVariable("NAQEL_RELEASED_PLUGINS");
        Assert.SkipWhen(released == null, "CI runs it, through build/check-released-plugins.py");
        var token = TestContext.Current.CancellationToken;
        var plugins = Path.Combine(_temp, "plugins");
        var catalog = new PluginCatalog(plugins, []);
        var packages = Directory.GetFiles(released, "*.nupkg");
        var problems = new List<string>();
        foreach (var package in packages)
        {
            try
            {
                await using var content = File.OpenRead(package);
                using var file = await catalog.OpenAsync(content, token);
                await catalog.InstallAsync(file, token);
            }
            catch (PluginProblemException ex)
            {
                problems.Add($"{Path.GetFileName(package)}: {ex.Message}");
            }
        }

        var set = await new PluginHost(new PluginHostOptions { PluginsDirectory = plugins, DataDirectory = Path.Combine(_temp, "data") }).LoadAsync(token);

        problems.AddRange(set.Failures.Select(failure => $"{Path.GetFileName(failure.Directory)}: {failure.Problem.Message}"));
        Assert.True(problems.Count == 0, $"The contracts no longer have what released plugins use. Put it back, or raise their major version:\n{string.Join('\n', problems)}");
        Assert.Equal(packages.Length, set.Plugins.Count);
    }
}
