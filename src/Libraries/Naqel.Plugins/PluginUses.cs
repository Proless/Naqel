namespace Naqel.Plugins;

/// <summary>
/// What a plugin can say it uses of the user's (<see cref="PluginManifest.Uses"/>), which Naqel tells the user before they install
/// it, and gives only to a plugin that says so. A plugin's project names them in <c>NaqelPluginUses</c>.
/// </summary>
public static class PluginUses
{
    /// <summary>The user's sign-ins to websites, with their cookies and passwords (<see cref="IPluginContext.Websites"/>).</summary>
    public const string WebsiteAccounts = "website-accounts";

    /// <summary>All of them.</summary>
    public static IReadOnlyList<string> All { get; } = [WebsiteAccounts];
}
