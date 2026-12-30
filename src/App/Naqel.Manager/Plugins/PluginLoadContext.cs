using System.Reflection;
using System.Runtime.Loader;

namespace Naqel.Manager;

/// <summary>
/// The load context of one plugin: from Naqel it gets .NET and the contracts, and nothing else. Everything it uses besides
/// is its own, from its folder, so two plugins can bring different versions of a library, and none depends on what Naqel
/// happens to use.
/// </summary>
/// <remarks>
/// The context can unload, and reads the plugin's assemblies into memory rather than from their files, so no file of
/// the plugin stays in use and its folder can be replaced or deleted while Naqel runs. Native libraries can only load
/// from their files, which then stay in use until the process ends.
/// </remarks>
internal sealed class PluginLoadContext : AssemblyLoadContext
{
    // The only assemblies of Naqel's whose types cross between a plugin and Naqel: a plugin's own copy of one would make its
    // resolvers and engines types Naqel doesn't know
    private static readonly string[] Shared = ["Naqel.Plugins", "Naqel.Abstractions"];

    private readonly AssemblyDependencyResolver _resolver;
    private PluginFault? _lastFault;
    private volatile bool _unresponsive;

    public PluginLoadContext(string pluginId, string mainAssembly, TimeSpan? answersWithin = null) : base(pluginId, isCollectible: true)
    {
        AnswersWithin = answersWithin ?? PluginGuard.AnswersWithin;
        PluginId = pluginId;
        MainAssembly = mainAssembly;
        Folder = Path.GetDirectoryName(mainAssembly)!;
        _resolver = new AssemblyDependencyResolver(mainAssembly);
    }

    /// <summary>The plugin the context belongs to.</summary>
    public string PluginId { get; }

    /// <summary>The path of the plugin's main assembly.</summary>
    public string MainAssembly { get; }

    /// <summary>The folder the plugin's assemblies are in.</summary>
    public string Folder { get; }

    /// <summary>How long the plugin has to answer what it's asked at once.</summary>
    public TimeSpan AnswersWithin { get; }

    /// <summary>
    /// Whether the plugin didn't answer what it was asked last, and hasn't since: it's asked nothing meanwhile.
    /// </summary>
    public bool Unresponsive
    {
        get => _unresponsive;
        set => _unresponsive = value;
    }

    /// <summary>What went wrong last in the plugin's code (<see cref="PluginGuard"/>), or <c>null</c>.</summary>
    public PluginFault? LastFault
    {
        get => Volatile.Read(ref _lastFault);
        set => Volatile.Write(ref _lastFault, value);
    }

    /// <summary>Whether a native library of the plugin loaded, whose file stays in use until the process ends.</summary>
    public bool UsesNativeFiles { get; private set; }

    /// <summary>Whether an assembly is one of the contracts', which a plugin shares with Naqel.</summary>
    public static bool IsShared(string? assembly) => Shared.Contains(assembly, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Loads an assembly of the plugin's from its file, read into memory first.
    /// </summary>
    public Assembly LoadFromFile(string path)
    {
        using var assembly = new MemoryStream(File.ReadAllBytes(path));
        var symbols = Path.ChangeExtension(path, ".pdb");
        if (!File.Exists(symbols))
        {
            return LoadFromStream(assembly);
        }
        using var pdb = new MemoryStream(File.ReadAllBytes(symbols));
        return LoadFromStream(assembly, pdb);
    }

    /// <summary>The path of an assembly the plugin brings, or <c>null</c>.</summary>
    public string? Find(AssemblyName assembly)
    {
        // The plugin's .deps.json if it has one, otherwise a file of that name next to it
        var path = _resolver.ResolveAssemblyToPath(assembly) ?? Path.Combine(Folder, assembly.Name + ".dll");
        return File.Exists(path) ? path : null;
    }

    protected override Assembly? Load(AssemblyName assemblyName)
    {
        if (assemblyName.Name == null || IsShared(assemblyName.Name))
        {
            return null;
        }
        if (Find(assemblyName) is { } path)
        {
            return LoadFromFile(path);
        }
        // Null has .NET look among Naqel's own libraries, which aren't the plugin's to use. Words in another language may be missing
        return PluginFit.IsNet(assemblyName.Name) || !string.IsNullOrEmpty(assemblyName.CultureName)
            ? null
            : throw new FileNotFoundException($"{PluginId} needs {assemblyName.Name}, which it doesn't include", assemblyName.Name + ".dll");
    }

    protected override IntPtr LoadUnmanagedDll(string unmanagedDllName)
    {
        var path = _resolver.ResolveUnmanagedDllToPath(unmanagedDllName);
        if (path == null)
        {
            return IntPtr.Zero;
        }
        UsesNativeFiles = true;
        return LoadUnmanagedDllFromPath(path);
    }
}
