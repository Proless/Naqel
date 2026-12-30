using System.IO.Compression;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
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

    /// <summary>
    /// The test plugin's assembly with another name in place of one its metadata has, no longer than that one, as if it had
    /// been built against something else.
    /// </summary>
    public static byte[] TestPluginWith(string name, string other)
    {
        var bytes = File.ReadAllBytes(TestPlugin);
        using var file = new PEReader(new MemoryStream([.. bytes]));
        var metadata = file.GetMetadataReader();
        var heap = file.PEHeaders.MetadataStartOffset + metadata.GetHeapMetadataOffset(HeapIndex.String);
        var at = bytes.AsSpan(heap, metadata.GetHeapSize(HeapIndex.String)).IndexOf(Encoding.UTF8.GetBytes($"\0{name}\0"));
        if (at < 0 || other.Length > name.Length)
        {
            throw new ArgumentException($"The test plugin can't have {other} for {name}");
        }
        bytes.AsSpan(heap + at + 1, name.Length).Clear();
        Encoding.UTF8.GetBytes(other).CopyTo(bytes, heap + at + 1);
        return bytes;
    }

    public static string Write(string feed, string id, string version, string? abstractions = null, bool tagged = true,
        bool manifest = true, string? manifestId = null, string assembly = "Naqel.TestPlugin.dll",
        IReadOnlyDictionary<string, byte[]>? extraFiles = null, bool includeAssembly = true, string? category = null, string? owners = null, string? homePage = null, string? license = null, string? uses = null, string? saysItUses = null)
    {
        Directory.CreateDirectory(feed);
        var path = Path.Combine(feed, $"{id}.{version}.nupkg");
        // A package built anew in the same version replaces the one before
        File.Delete(path);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);

        abstractions ??= Current;
        var tags = tagged ? $"{PluginCatalog.PackageTag} {PluginCatalog.ApiTagPrefix}{abstractions}" : "library";
        if (category != null)
        {
            tags += $" {PluginCatalog.CategoryTagPrefix}{category}";
        }
        if ((saysItUses ?? uses) is { Length: > 0 } said)
        {
            tags += $" {PluginCatalog.UsesTagPrefix}{said}";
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
                {(tagged ? $"<packageTypes><packageType name=\"{PluginCatalog.PackageType}\" /></packageTypes>" : "")}
              </metadata>
            </package>
            """);
        if (manifest)
        {
            var content = new PluginManifest { Id = manifestId ?? id, Name = id, Version = version, ApiVersion = abstractions, Assembly = assembly, Category = category, Uses = uses == null ? [] : [uses] };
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

    /// <summary>
    /// A ZIP file of a plugin's folder, as its project is built into it: the manifest beside its assembly, all in
    /// <paramref name="folder"/> where that's given.
    /// </summary>
    public static MemoryStream Zip(string id, string version = "1.0.0", string folder = "", string? abstractions = null, IReadOnlyDictionary<string, byte[]>? extraFiles = null)
    {
        var content = new MemoryStream();
        using (var zip = new ZipArchive(content, ZipArchiveMode.Create, leaveOpen: true))
        {
            Add(zip, folder + PluginManifest.FileName, JsonSerializer.Serialize(new PluginManifest { Id = id, Name = id, Version = version, ApiVersion = abstractions ?? Current, Assembly = "Naqel.TestPlugin.dll" }));
            zip.CreateEntryFromFile(TestPlugin, folder + "Naqel.TestPlugin.dll");
            foreach (var (name, bytes) in extraFiles ?? new Dictionary<string, byte[]>())
            {
                using var stream = zip.CreateEntry(folder + name).Open();
                stream.Write(bytes);
            }
        }
        content.Position = 0;
        return content;
    }

    private static void Add(ZipArchive zip, string name, string text)
    {
        using var stream = zip.CreateEntry(name).Open();
        stream.Write(Encoding.UTF8.GetBytes(text));
    }
}
