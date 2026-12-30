using Naqel.Manager;

namespace Naqel.Plugin.Tests;

/// <summary>
/// The plugin under test as Naqel has it once it's installed: its build output in a folder, loaded from there.
/// </summary>
internal static class InstalledPlugin
{
    /// <summary>
    /// The plugin's build output.
    /// </summary>
    public static readonly string Output = Path.Combine(AppContext.BaseDirectory, "plugin");

    /// <summary>
    /// Copies the plugin into the plugins folder of a Naqel whose files are in <paramref name="naqel"/>, by its id or
    /// <paramref name="name"/>, and returns its folder there.
    /// </summary>
    public static string Install(string naqel, string? name = null)
    {
        // A plugin's folder is named by its id, as its assembly is
        name ??= Path.GetFileNameWithoutExtension(Directory.GetFiles(Output, "Naqel.Plugin.*.dll").Single());
        var directory = Path.Combine(naqel, "plugins", name);
        foreach (var file in Directory.GetFiles(Output, "*", SearchOption.AllDirectories))
        {
            var to = Path.Combine(directory, Path.GetRelativePath(Output, file));
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(file, to);
        }
        return directory;
    }

    /// <summary>
    /// The host of the plugins installed in <paramref name="naqel"/>.
    /// </summary>
    public static PluginHost Host(string naqel) =>
        new(new PluginHostOptions { PluginsDirectory = Path.Combine(naqel, "plugins"), DataDirectory = Path.Combine(naqel, "data") });

    /// <summary>
    /// Installs the plugin in <paramref name="naqel"/> and loads it.
    /// </summary>
    public static async Task<LoadedPlugin> LoadAsync(string naqel)
    {
        Install(naqel);
        var set = await Host(naqel).LoadAsync(TestContext.Current.CancellationToken);
        Assert.Empty(set.Failures);
        return Assert.Single(set.Plugins);
    }
}
