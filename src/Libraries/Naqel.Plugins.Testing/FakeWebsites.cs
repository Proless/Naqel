namespace Naqel.Plugins.Testing;

/// <summary>
/// The websites the user is signed in to in a test, which says to which. As in the app, only a plugin that says it uses them
/// gets them.
/// </summary>
public sealed class FakeWebsites : IWebsites
{
    private readonly PluginManifest _manifest;
    private readonly List<WebsiteSignIn> _signIns = [];

    internal FakeWebsites(PluginManifest manifest)
    {
        _manifest = manifest;
    }

    /// <summary>The cookies the plugin gave back last, or none until it did.</summary>
    public IReadOnlyList<WebsiteCookie> Renewed { get; private set; } = [];

    /// <summary>Signs in to a site, as the user would, instead of the sign-in before.</summary>
    public void SignIn(WebsiteSignIn signIn)
    {
        ArgumentNullException.ThrowIfNull(signIn);
        SignOut(signIn.Site);
        _signIns.Add(signIn);
    }

    /// <summary>Signs out of a site.</summary>
    public void SignOut(string site) => _signIns.RemoveAll(known => known.Site == site);

    /// <inheritdoc />
    public Task<IReadOnlyList<WebsiteSignIn>> GetSignInsAsync(CancellationToken cancellationToken)
    {
        Check();
        return Task.FromResult<IReadOnlyList<WebsiteSignIn>>([.. _signIns]);
    }

    /// <inheritdoc />
    public Task RenewAsync(IReadOnlyList<WebsiteSignIn> given, IReadOnlyList<WebsiteCookie> cookies, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(given);
        ArgumentNullException.ThrowIfNull(cookies);
        Check();
        Renewed = [.. cookies];
        return Task.CompletedTask;
    }

    private void Check()
    {
        if (!_manifest.Uses.Contains(PluginUses.WebsiteAccounts))
        {
            throw new InvalidOperationException($"The plugin's project needs <NaqelPluginUses>{PluginUses.WebsiteAccounts}</NaqelPluginUses> to use the user's website accounts");
        }
    }
}
