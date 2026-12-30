using Naqel.Plugins;
using Naqel.Plugins.Testing;

namespace Naqel.Manager.Tests.Fakes;

/// <summary>
/// Checks the translations of a plugin these tests load from its build output rather than reference.
/// </summary>
internal static class PluginTranslationAssert
{
    /// <summary>
    /// Fails unless the plugin has every text of what it registers in Arabic and German.
    /// </summary>
    public static async Task CompleteAsync(LoadedPlugin plugin)
    {
        var type = plugin.Context!.Assemblies.SelectMany(assembly => assembly.GetExportedTypes()).Single(type => type.IsClass && type.IsAssignableTo(typeof(INaqelPlugin)));
        await using var naqel = new FakeNaqel(plugin.Directory);
        naqel.Register((INaqelPlugin)Activator.CreateInstance(type)!);
        Assert.Empty(naqel.FindTranslationProblems(["ar", "de"]));
    }
}
