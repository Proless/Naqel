using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using Naqel.Plugins;

namespace Naqel.Manager;

/// <summary>
/// Whether a plugin fits this Naqel, found out before any of its code runs: that it's built for these contracts and this
/// .NET, brings every library it needs, and uses nothing of the contracts that isn't there. The last doesn't go by a
/// version, as whoever set it may have got it wrong.
/// </summary>
internal static class PluginFit
{
    // How many missing parts a message names
    private const int Few = 3;

    private static readonly HashSet<string> NetLibraries = ReadNetLibraries();

    /// <summary>
    /// Whether an assembly is one of .NET's own, which every plugin gets from Naqel; those of ASP.NET Core and of the
    /// packages Naqel uses aren't.
    /// </summary>
    public static bool IsNet(string assembly) => NetLibraries.Contains(assembly) || assembly.StartsWith("System.Private.", StringComparison.Ordinal);

    /// <summary>Checks a plugin in a folder, as it's about to be installed.</summary>
    /// <exception cref="PluginProblemException">It doesn't fit, and why</exception>
    public static void Check(PluginManifest manifest, string directory)
    {
        Check(manifest);
        var context = new PluginLoadContext(manifest.Id, MainAssemblyOf(manifest, directory));
        try
        {
            Check(context);
        }
        finally
        {
            context.Unload();
        }
    }

    /// <summary>Checks that a plugin is built for these contracts and this system, from its manifest alone.</summary>
    /// <exception cref="PluginProblemException">It isn't</exception>
    public static void Check(PluginManifest manifest)
    {
        if (!PluginContract.Supports(manifest.ApiVersion))
        {
            throw new PluginProblemException(PluginProblem.Of("plugins.otherContract", ("built", manifest.ApiVersion), ("current", PluginContract.Version.ToString(3))));
        }
        if (manifest.OnlyOn is { } system && !OperatingSystem.IsOSPlatform(system))
        {
            throw new PluginProblemException(PluginProblem.Of("plugins.otherSystem", ("system", system switch { "windows" => "Windows", "linux" => "Linux", _ => system })));
        }
    }

    /// <summary>Where a plugin's main assembly is.</summary>
    /// <exception cref="PluginProblemException">It isn't in the plugin's folder</exception>
    public static string MainAssemblyOf(PluginManifest manifest, string directory)
    {
        var path = Path.GetFullPath(Path.Combine(directory, manifest.Assembly));
        return path.StartsWith(Path.GetFullPath(directory) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) && File.Exists(path)
            ? path
            : throw new PluginProblemException($"its assembly {manifest.Assembly} isn't in its folder");
    }

    /// <summary>
    /// Checks the assemblies a context loads a plugin from, and loads those that use the contracts, without running any of
    /// their code.
    /// </summary>
    /// <returns>The plugin's main assembly</returns>
    /// <exception cref="PluginProblemException">The plugin doesn't fit, and why</exception>
    public static Assembly Check(PluginLoadContext context)
    {
        using var file = Open(context.MainAssembly);
        MetadataReader metadata;
        try
        {
            metadata = file.GetMetadataReader();
        }
        catch (Exception ex) when (ex is BadImageFormatException or InvalidOperationException)
        {
            throw new PluginProblemException($"{Path.GetFileName(context.MainAssembly)} isn't a .NET assembly", ex);
        }
        CheckLibraries(metadata, context);
        var main = context.LoadFromFile(context.MainAssembly);
        CheckUses(metadata, main);
        foreach (var path in Directory.GetFiles(context.Folder, "*.dll").Where(path => !Path.GetFileName(path).Equals(Path.GetFileName(context.MainAssembly), StringComparison.OrdinalIgnoreCase)))
        {
            CheckLibrary(path, context);
        }
        return main;
    }

    private static PEReader Open(string path) => new(new MemoryStream(File.ReadAllBytes(path)));

    // A library the plugin brings may use the contracts too, such as one that implements a storage
    private static void CheckLibrary(string path, PluginLoadContext context)
    {
        using var file = Open(path);
        MetadataReader metadata;
        try
        {
            if (!file.HasMetadata)
            {
                // A native one
                return;
            }
            metadata = file.GetMetadataReader();
        }
        catch (BadImageFormatException)
        {
            // Nothing of .NET's, or broken, which shows if it's needed
            return;
        }
        if (metadata.AssemblyReferences.Any(handle => PluginLoadContext.IsShared(NameOf(metadata, handle))))
        {
            CheckUses(metadata, context.LoadFromAssemblyName(new AssemblyName(metadata.GetString(metadata.GetAssemblyDefinition().Name))));
        }
    }

    // What a plugin's own code needs has to be there. Its libraries may name others they do without, and fail if they ask for one
    private static void CheckLibraries(MetadataReader metadata, PluginLoadContext context)
    {
        var needed = metadata.AssemblyReferences
            .Select(handle => (Name: NameOf(metadata, handle), metadata.GetAssemblyReference(handle).Version))
            .Where(library => !PluginLoadContext.IsShared(library.Name) && context.Find(new AssemblyName(library.Name)) == null)
            .ToList();
        // .NET's libraries have its version, but for a few kept as they were, whose is lower
        if (needed.Where(library => library.Name.StartsWith("System.", StringComparison.Ordinal)).Select(library => library.Version).Max() is { } newest && newest.Major > Environment.Version.Major)
        {
            throw new PluginProblemException(PluginProblem.Of("plugins.otherNet", ("needed", newest.ToString(2)), ("current", Environment.Version.ToString(2))));
        }
        if (needed.Find(library => !IsNet(library.Name)).Name is { } missing)
        {
            throw new PluginProblemException(PluginProblem.Of("plugins.needsLibrary", ("library", missing)));
        }
    }

    // Everything an assembly uses of the contracts has to exist, and its types have to be whole with them
    private static void CheckUses(MetadataReader metadata, Assembly assembly)
    {
        var missing = new List<string>();
        foreach (var handle in metadata.TypeReferences.Where(handle => IsOfContracts(metadata, handle)))
        {
            if (!Exists(() => assembly.ManifestModule.ResolveType(MetadataTokens.GetToken(handle))))
            {
                missing.Add(metadata.GetString(metadata.GetTypeReference(handle).Name));
            }
        }
        if (missing.Count == 0)
        {
            foreach (var handle in metadata.MemberReferences)
            {
                var member = metadata.GetMemberReference(handle);
                if (IsOfContracts(metadata, member.Parent) && !Exists(() => assembly.ManifestModule.ResolveMember(MetadataTokens.GetToken(handle))))
                {
                    missing.Add($"{metadata.GetString(metadata.GetTypeReference((TypeReferenceHandle)member.Parent).Name)}.{metadata.GetString(member.Name)}");
                }
            }
        }
        if (missing.Count == 0)
        {
            try
            {
                _ = assembly.GetTypes();
            }
            catch (ReflectionTypeLoadException ex)
            {
                // One without a member its interface has here, say; a library that's missing is another matter
                missing.AddRange(ex.LoaderExceptions.OfType<TypeLoadException>().Select(problem => problem.TypeName.Split(',')[0]));
            }
        }
        if (missing.Count > 0)
        {
            var names = missing.Distinct(StringComparer.Ordinal).ToList();
            throw new PluginProblemException(PluginProblem.Of("plugins.missingApi", ("names", string.Join(", ", names.Take(Few)) + (names.Count > Few ? ", …" : ""))));
        }
    }

    private static bool Exists(Func<object?> resolve)
    {
        try
        {
            return resolve() != null;
        }
        catch (Exception ex) when (ex is TypeLoadException or MissingMemberException)
        {
            return false;
        }
    }

    // A type of the contracts', or one within it
    private static bool IsOfContracts(MetadataReader metadata, EntityHandle type)
    {
        while (type.Kind == HandleKind.TypeReference)
        {
            var scope = metadata.GetTypeReference((TypeReferenceHandle)type).ResolutionScope;
            if (scope.Kind == HandleKind.AssemblyReference)
            {
                return PluginLoadContext.IsShared(NameOf(metadata, (AssemblyReferenceHandle)scope));
            }
            type = scope;
        }
        return false;
    }

    private static string NameOf(MetadataReader metadata, AssemblyReferenceHandle handle) => metadata.GetString(metadata.GetAssemblyReference(handle).Name);

    // The project writes it as it's built, from what .NET offers it
    private static HashSet<string> ReadNetLibraries()
    {
        using var stream = typeof(PluginFit).Assembly.GetManifestResourceStream("net-libraries.txt")!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);
    }
}
