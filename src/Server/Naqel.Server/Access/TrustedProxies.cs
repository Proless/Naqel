using System.Net;
using Microsoft.AspNetCore.HttpOverrides;

namespace Naqel.Server.Access;

/// <summary>
/// The reverse proxies whose word on who asks is taken (<c>TrustedProxies</c>, <c>NAQEL_TRUSTEDPROXIES</c>): their addresses
/// or networks, separated by commas. Behind a proxy every request comes from the proxy's address, so without it all share
/// one limit on signing in, and whoever guesses the password keeps everyone out. None is trusted unless it's named, as
/// anyone can send the header a proxy says it in, and a proxy that isn't set up to write it passes it on.
/// </summary>
internal sealed class TrustedProxies
{
    private readonly List<System.Net.IPNetwork> _networks = [];

    /// <summary>Whether there's one.</summary>
    public bool Any => _networks.Count > 0;

    /// <exception cref="InvalidOperationException">It isn't a list of addresses and networks</exception>
    public static TrustedProxies Of(string? configured)
    {
        var proxies = new TrustedProxies();
        foreach (var each in (configured ?? "").Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (IPAddress.TryParse(each, out var address))
            {
                proxies._networks.Add(new System.Net.IPNetwork(address, address.GetAddressBytes().Length * 8));
            }
            else if (System.Net.IPNetwork.TryParse(each, out var network))
            {
                proxies._networks.Add(network);
            }
            else
            {
                throw new InvalidOperationException($"TrustedProxies (NAQEL_TRUSTEDPROXIES) has \"{each}\", which is neither an address, such as 192.168.1.2, nor a network, such as 172.18.0.0/16");
            }
        }
        return proxies;
    }

    /// <summary>
    /// Has the address of whoever asks read from <c>X-Forwarded-For</c>: its last one that isn't a trusted proxy's, as each
    /// proxy adds who asked it, and what comes before could be anyone's. Whether they asked over HTTPS is read from
    /// <c>X-Forwarded-Proto</c>, so the sign-in's cookie is kept to it.
    /// </summary>
    public void Apply(ForwardedHeadersOptions options)
    {
        options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        options.ForwardLimit = null;
        options.KnownProxies.Clear();
        options.KnownIPNetworks.Clear();
        foreach (var network in _networks)
        {
            options.KnownIPNetworks.Add(network);
        }
    }
}
