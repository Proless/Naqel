using System.Diagnostics;
using System.Text.Json;
using Naqel.Plugins;

namespace Naqel.Manager.Tests;

/// <summary>
/// A plugin's category as the build targets of <c>Naqel.Abstractions</c> check and write it, evaluated by MSBuild for a
/// project that has nothing but its category.
/// </summary>
public sealed class PluginCategoryTests : IDisposable
{
    private static readonly string Targets = Path.Combine(AppContext.BaseDirectory, "plugin-targets", "Naqel.Abstractions.targets");

    private readonly string _temp = Directory.CreateTempSubdirectory("NaqelCategoryTests").FullName;

    public void Dispose() => Directory.Delete(_temp, recursive: true);

    private async Task<(int ExitCode, string Output)> RunAsync(string? category, params string[] arguments)
    {
        var project = Path.Combine(_temp, "plugin.proj");
        await File.WriteAllTextAsync(project, $"""
            <Project>
              <PropertyGroup>
                <NaqelPlugin>true</NaqelPlugin>
                <NaqelPluginCategory>{category}</NaqelPluginCategory>
                <PackageTags>acme</PackageTags>
              </PropertyGroup>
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
        var (exitCode, output) = await RunAsync(PluginCategories.FileHost, "-getProperty:NaqelPluginCategories", "-getProperty:PackageTags");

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
    [InlineData("media;storage", false)]
    public async Task A_category_that_isnt_one_fails_the_build_which_names_those_that_are(string? category, bool builds)
    {
        var (exitCode, output) = await RunAsync(category, "-t:NaqelCheckPluginCategory");

        Assert.True(exitCode == 0 == builds, output);
        if (!builds)
        {
            Assert.Contains($"{category} isn't a plugin category", output, StringComparison.Ordinal);
            Assert.Contains(string.Join(", ", PluginCategories.All), output, StringComparison.Ordinal);
        }
    }
}
