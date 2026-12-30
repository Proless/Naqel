using System.Diagnostics;
using System.Text.Json;
using Naqel.Plugins;

namespace Naqel.Manager.Tests;

/// <summary>
/// What the build targets of <c>Naqel.Plugins</c> check of a plugin, evaluated by MSBuild for a project that has
/// nothing but its category and its references.
/// </summary>
public sealed class PluginTargetsTests : IDisposable
{
    private static readonly string Targets = Path.Combine(AppContext.BaseDirectory, "plugin-targets", "Naqel.Plugins.targets");

    private readonly string _temp = Directory.CreateTempSubdirectory("NaqelTargetsTests").FullName;

    public void Dispose() => Directory.Delete(_temp, recursive: true);

    private async Task<(int ExitCode, string Output)> RunAsync(string? category, string references, params string[] arguments)
    {
        var project = Path.Combine(_temp, "plugin.proj");
        await File.WriteAllTextAsync(project, $"""
            <Project>
              <PropertyGroup>
                <NaqelPlugin>true</NaqelPlugin>
                <NaqelPluginCategory>{category}</NaqelPluginCategory>
                <PackageTags>acme</PackageTags>
              </PropertyGroup>
              <ItemGroup>
                <ReferencePath Include="{references}" />
              </ItemGroup>
              <Import Project="{Targets}" />
            </Project>
            """, TestContext.Current.CancellationToken);
        var start = new ProcessStartInfo("dotnet", ["msbuild", project, "-nologo", "-nodeReuse:false", .. arguments]) { RedirectStandardOutput = true, RedirectStandardError = true };
        using var process = Process.Start(start)!;
        var error = process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
        var output = await process.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
        await process.WaitForExitAsync(TestContext.Current.CancellationToken);
        return (process.ExitCode, output + await error);
    }

    [Fact]
    public async Task The_build_targets_have_the_categories_of_the_contracts_and_tag_a_package_with_its_own()
    {
        var (exitCode, output) = await RunAsync(PluginCategories.FileHost, "Naqel.Plugins.dll", "-getProperty:NaqelPluginCategories", "-getProperty:PackageTags");

        Assert.True(exitCode == 0, output);
        var properties = JsonDocument.Parse(output).RootElement.GetProperty("Properties");
        Assert.Equal(PluginCategories.All, properties.GetProperty("NaqelPluginCategories").GetString()!.Split(';'));
        Assert.Equal("naqel-plugin naqel-category-file-host acme", properties.GetProperty("PackageTags").GetString());
    }

    [Theory]
    [InlineData(PluginCategories.Storage, true)]
    [InlineData(null, true)]
    [InlineData("storages", false)]
    [InlineData("Storage", false)]
    public async Task A_category_that_isnt_one_fails_the_build_which_names_those_that_are(string? category, bool builds)
    {
        var (exitCode, output) = await RunAsync(category, "Naqel.Plugins.dll", "-t:NaqelCheckPluginCategory");

        Assert.True(exitCode == 0 == builds, output);
        if (!builds)
        {
            Assert.Contains($"{category} isn't a plugin category", output, StringComparison.Ordinal);
            Assert.Contains(string.Join(", ", PluginCategories.All), output, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData(PluginUses.WebsiteAccounts, true)]
    [InlineData("everything", false)]
    public async Task What_a_plugin_uses_is_tagged_and_anything_it_cant_use_fails_the_build(string use, bool builds)
    {
        var (exitCode, output) = await RunAsync(null, "Naqel.Plugins.dll", "-t:NaqelCheckPluginUses", $"-p:NaqelPluginUses={use}", "-getProperty:NaqelPluginUsable", "-getProperty:PackageTags");

        Assert.True(exitCode == 0 == builds, output);
        if (builds)
        {
            var properties = JsonDocument.Parse(output).RootElement.GetProperty("Properties");
            Assert.Equal(PluginUses.All, properties.GetProperty("NaqelPluginUsable").GetString()!.Split(';'));
            Assert.Equal($"naqel-plugin naqel-uses-{use} acme", properties.GetProperty("PackageTags").GetString());
        }
        else
        {
            Assert.Contains($"{use} isn't something a plugin can say it uses", output, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("linux", true)]
    [InlineData("macos", false)]
    public async Task A_system_naqel_doesnt_run_on_fails_the_build(string system, bool builds)
    {
        var (exitCode, output) = await RunAsync(null, "Naqel.Plugins.dll", "-t:NaqelCheckPluginSystem", $"-p:NaqelPluginOnlyOn={system}");

        Assert.True(exitCode == 0 == builds, output);
        Assert.Equal(!builds, output.Contains($"{system} isn't a system Naqel runs on", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("Naqel.Plugins.dll;Naqel.Abstractions.dll;Naqel.Http.dll;Acme.Naqel.Core.dll", null)]
    [InlineData("Naqel.Plugins.dll;Naqel.Abstractions.dll;Naqel.Core.dll;Naqel.Data.dll", "Naqel.Core, Naqel.Data")]
    public async Task A_plugin_that_references_the_apps_own_parts_fails_the_build_which_names_them(string references, string? refused)
    {
        var (exitCode, output) = await RunAsync(null, references, "-t:NaqelCheckPluginReferences");

        Assert.True(exitCode == 0 == (refused == null), output);
        Assert.Equal(refused != null, output.Contains($"A plugin can't use {refused}, which", StringComparison.Ordinal));
    }
}
