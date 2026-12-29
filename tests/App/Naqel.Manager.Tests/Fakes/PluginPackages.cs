using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Naqel.Plugins;

namespace Naqel.Manager.Tests.Fakes;

/// <summary>
/// Writes NuGet packages into a folder, which NuGet reads as a source: plugin packages built from the test plugin, and
/// packages that are broken in the ways the catalog must refuse.
/// </summary>
public static class PluginPackages
{
    public static readonly string TestPlugin = Path.Combine(AppContext.BaseDirectory, "test-plugin", "Naqel.TestPlugin.dll");

    /// <summary>The version of the plugin contracts this Naqel has, as a plugin built against it says it.</summary>
    public static string Current => PluginContract.Version.ToString(3);

    /// <summary>A version of the contracts a newer Naqel has, after a change that breaks plugins.</summary>
    public static string NextMajor => $"{PluginContract.Version.Major + 1}.0.0";

    /// <summary>A version of the contracts a newer Naqel has, with an addition.</summary>
    public static string NextMinor => $"{PluginContract.Version.Major}.{PluginContract.Version.Minor + 1}.0";

    /// <summary>A version of the contracts an older Naqel had, before a change that broke plugins.</summary>
    public static string PreviousMajor => $"{PluginContract.Version.Major - 1}.0.0";

    public static string Write(string feed, string id, string version, string? abstractions = null, bool tagged = true,
        bool manifest = true, string? manifestId = null, string assembly = "Naqel.TestPlugin.dll",
        IReadOnlyDictionary<string, byte[]>? extraFiles = null, bool includeAssembly = true, string? category = null, string? owners = null, string? homePage = null, string? license = null)
    {
        Directory.CreateDirectory(feed);
        var path = Path.Combine(feed, $"{id}.{version}.nupkg");
        // A package built anew in the same version replaces the one before
        File.Delete(path);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);

        abstractions ??= Current;
        var tags = tagged ? $"{PluginCatalog.PackageTag} {PluginCatalog.AbstractionsTagPrefix}{abstractions}" : "library";
        if (category != null)
        {
            tags += $" {PluginCatalog.CategoryTagPrefix}{category}";
        }
        Add(zip, $"{id}.nuspec", $"""
            <?xml version="1.0" encoding="utf-8"?>
            <package xmlns="http://schemas.microsoft.com/packaging/2013/05/nuspec.xsd">
              <metadata>
                <id>{id}</id>
                <version>{version}</version>
                <title>{id} plugin</title>
                <authors>Tests</authors>
                {(owners == null ? "" : $"<owners>{owners}</owners>")}
                {(homePage == null ? "" : $"<projectUrl>{homePage}</projectUrl>")}
                {(license == null ? "" : $"<license type=\"expression\">{license}</license>")}
                <description>A plugin for tests</description>
                <tags>{tags}</tags>
              </metadata>
            </package>
            """);
        if (manifest)
        {
            var content = new PluginManifest { Id = manifestId ?? id, Name = id, Version = version, AbstractionsVersion = abstractions, Assembly = assembly, Category = category };
            Add(zip, PluginManifest.FileName, JsonSerializer.Serialize(content));
        }
        if (includeAssembly)
        {
            zip.CreateEntryFromFile(TestPlugin, "plugin/Naqel.TestPlugin.dll");
        }
        foreach (var (name, bytes) in extraFiles ?? new Dictionary<string, byte[]>())
        {
            using var stream = zip.CreateEntry(name).Open();
            stream.Write(bytes);
        }
        return path;
    }

    private static void Add(ZipArchive zip, string name, string text)
    {
        using var stream = zip.CreateEntry(name).Open();
        stream.Write(Encoding.UTF8.GetBytes(text));
    }
}
