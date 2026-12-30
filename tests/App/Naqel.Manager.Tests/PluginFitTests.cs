using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using Naqel.Plugins;

namespace Naqel.Manager.Tests;

/// <summary>
/// Whether a plugin fits is found out before its code runs, from the test plugin changed as if it had been built against
/// something else.
/// </summary>
public sealed class PluginFitTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "NaqelFitTests", Guid.NewGuid().ToString("N"));

    public PluginFitTests() => Directory.CreateDirectory(_folder);

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static PluginManifest Manifest => new() { Id = "Naqel.TestPlugin", ApiVersion = Fakes.PluginPackages.Current, Assembly = "Naqel.TestPlugin.dll" };

    private void Write(byte[] assembly) => File.WriteAllBytes(Path.Combine(_folder, "Naqel.TestPlugin.dll"), assembly);

    private string ProblemOf(byte[] assembly)
    {
        Write(assembly);
        return Assert.Throws<PluginProblemException>(() => PluginFit.Check(Manifest, _folder)).Problem.Message;
    }

    [Fact]
    public void A_plugin_that_uses_what_these_contracts_have_fits()
    {
        Write(File.ReadAllBytes(Fakes.PluginPackages.TestPlugin));

        PluginFit.Check(Manifest, _folder);
    }

    [Fact]
    public void One_that_needs_a_library_it_doesnt_bring_doesnt_fit_though_naqel_has_it() =>
        Assert.Equal("Needs Naqel.Core, which it doesn't include", ProblemOf(Fakes.PluginPackages.TestPluginWith("System.Linq", "Naqel.Core")));

    [Theory]
    [InlineData("SettingCondition", "SettingConditiox", "SettingConditiox")]
    [InlineData("AddBackgroundWork", "AddBackgroundWorx", "IPluginRegistry.AddBackgroundWorx")]
    // Its observers don't have what the interface has here
    [InlineData("OnEventAsync", "OnEventAsynx", "Naqel.TestPlugin.Repeater, Naqel.TestPlugin.FileObserver")]
    public void One_that_uses_what_these_contracts_dont_have_doesnt_fit_whatever_version_it_says(string name, string other, string missing) =>
        Assert.Equal($"Uses parts of the plugin API this version of Naqel doesn't have: {missing}", ProblemOf(Fakes.PluginPackages.TestPluginWith(name, other)));

    [Fact]
    public void One_built_for_a_newer_net_doesnt_fit()
    {
        var bytes = File.ReadAllBytes(Fakes.PluginPackages.TestPlugin);
        using var file = new PEReader(new MemoryStream([.. bytes]));
        var metadata = file.GetMetadataReader();
        var runtime = metadata.AssemblyReferences.Single(handle => metadata.GetString(metadata.GetAssemblyReference(handle).Name) == "System.Runtime");
        // A reference's row starts with its major version
        bytes[file.PEHeaders.MetadataStartOffset + metadata.GetTableMetadataOffset(TableIndex.AssemblyRef) + (MetadataTokens.GetRowNumber(runtime) - 1) * metadata.GetTableRowSize(TableIndex.AssemblyRef)] = 99;

        Assert.StartsWith("Needs .NET 99.0.", ProblemOf(bytes), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("windows", "Runs only on Windows")]
    [InlineData("linux", "Runs only on Linux")]
    public void One_for_one_system_doesnt_fit_on_the_other(string system, string refused)
    {
        var manifest = Manifest with { OnlyOn = system };

        if (OperatingSystem.IsOSPlatform(system))
        {
            PluginFit.Check(manifest);
        }
        else
        {
            Assert.Equal(refused, Assert.Throws<PluginProblemException>(() => PluginFit.Check(manifest)).Problem.Message);
        }
    }

    [Fact]
    public void A_plugin_gets_net_and_the_contracts_from_naqel_and_nothing_else()
    {
        var context = new PluginLoadContext("Naqel.TestPlugin", Fakes.PluginPackages.TestPlugin);

        Assert.Same(typeof(INaqelPlugin).Assembly, context.LoadFromAssemblyName(new AssemblyName("Naqel.Plugins")));
        Assert.Same(typeof(ITransferSource).Assembly, context.LoadFromAssemblyName(new AssemblyName("Naqel.Abstractions")));
        Assert.Same(typeof(Enumerable).Assembly, context.LoadFromAssemblyName(new AssemblyName("System.Linq")));
        Assert.Throws<FileNotFoundException>(() => context.LoadFromAssemblyName(typeof(PluginHost).Assembly.GetName()));
        // One that asks whether something is there hears that it isn't
        using (context.EnterContextualReflection())
        {
            Assert.Null(Type.GetType(typeof(PluginHost).AssemblyQualifiedName!));
        }
    }
}
