using System.Reflection;
using System.Runtime.Loader;

namespace Naqel.Manager;

/// <summary>
/// The load context of one plugin: its own assemblies come from its folder, so two plugins can bring different
/// versions of a library, while the contracts they share with Naqel always come from Naqel itself.
/// </summary>
/// <remarks>
/// The context can unload, and reads the plugin's assemblies into memory rather than from their files, so no file of
/// the plugin stays in use and its folder can be replaced or deleted while Naqel runs. Native libraries can only load
/// from their files, which then stay in use until the process ends.
/// </remarks>
internal sealed class PluginLoadContext : AssemblyLoadContext
{
    // The only assembly whose types cross between a plugin and Naqel: a plugin's own copy of it would make its
    // resolvers and engines types Naqel doesn't know. Anything else, Naqel.Core included, a plugin brings itself
    private const string Shared = "Naqel.Abstractions";

    private readonly string _directory;
    private readonly AssemblyDependencyResolver _resolver;
    private PluginFault? _lastFault;

    public PluginLoadContext(string pluginId, string mainAssembly) : base(pluginId, isCollectible: true)
    {
        PluginId = pluginId;
        _directory = Path.GetDirectoryName(mainAssembly)!;
        _resolver = new AssemblyDependencyResolver(mainAssembly);
    }

    /// <summary>The plugin the context belongs to.</summary>
    public string PluginId { get; }

    /// <summary>What went wrong last in the plugin's code (<see cref="PluginGuard"/>), or <c>null</c>.</summary>
    public PluginFault? LastFault
    {
        get => Volatile.Read(ref _lastFault);
        set => Volatile.Write(ref _lastFault, value);
    }

    /// <summary>Whether a native library of the plugin loaded, whose file stays in use until the process ends.</summary>
    public bool UsesNativeFiles { get; private set; }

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

    protected override Assembly? Load(AssemblyName assemblyName)
    {
        if (assemblyName.Name == null || string.Equals(assemblyName.Name, Shared, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }
        // The plugin's .deps.json if it has one, otherwise a file of that name next to it
        var path = _resolver.ResolveAssemblyToPath(assemblyName) ?? Path.Combine(_directory, assemblyName.Name + ".dll");
        return File.Exists(path) ? LoadFromFile(path) : null;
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
