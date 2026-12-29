using System.Net;
using System.Text;
using System.Text.Json;
using System.Web;

namespace Naqel.Manager.Tests.Fakes;

/// <summary>
/// A NuGet feed's search on the loopback address: of many packages, of which few are plugins, it answers the first as
/// many as it's asked for, of a package type where it knows those.
/// </summary>
internal sealed class FakeFeed : IDisposable
{
    private readonly HttpListener _listener;
    private readonly bool _knowsTypes;
    private readonly List<(string Id, string Tags, string? Type)> _packages;

    public FakeFeed(bool knowsTypes, IEnumerable<string> plugins)
    {
        _knowsTypes = knowsTypes;
        // Others' libraries come first, more than a search answers at once
        _packages = [.. Enumerable.Range(0, 300).Select(i => ($"Some.Library{i}", "library", (string?)null)),
            .. plugins.Select(id => (id, $"{PluginCatalog.PackageTag} {PluginCatalog.AbstractionsTagPrefix}{PluginPackages.Current}", (string?)PluginCatalog.PackageType))];
        // A listener can't have the system pick its port, so another is tried where one is taken
        for (var attempt = 0; ; attempt++)
        {
            Address = $"http://127.0.0.1:{Random.Shared.Next(20000, 60000)}/";
            _listener = new HttpListener { Prefixes = { Address } };
            try
            {
                _listener.Start();
                break;
            }
            catch (HttpListenerException) when (attempt < 20)
            {
            }
        }
        _ = AnswerAsync();
    }

    private string Address { get; }

    public string Index => Address + "index.json";

    public void Dispose() => _listener.Close();

    private async Task AnswerAsync()
    {
        while (_listener.IsListening)
        {
            HttpListenerContext context;
            try
            {
                context = await _listener.GetContextAsync();
            }
            catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException)
            {
                return;
            }
            var answer = context.Request.Url!.AbsolutePath == "/index.json" ? Services() : Search(HttpUtility.ParseQueryString(context.Request.Url.Query));
            context.Response.ContentType = "application/json";
            await context.Response.OutputStream.WriteAsync(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(answer)));
            context.Response.Close();
        }
    }

    private Dictionary<string, object> Services() => new()
    {
        ["version"] = "3.0.0",
        ["resources"] = new[] { "SearchQueryService/3.0.0-beta" }.Concat(_knowsTypes ? ["SearchQueryService/3.5.0"] : [])
            .Select(type => new Dictionary<string, string> { ["@id"] = Address + "query", ["@type"] = type })
    };

    private object Search(System.Collections.Specialized.NameValueCollection asked)
    {
        var words = (asked["q"] ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var found = _packages
            .Where(package => !_knowsTypes || asked["packageType"] is not { Length: > 0 } type || package.Type == type)
            .Where(package => words.All(word => package.Id.Contains(word, StringComparison.OrdinalIgnoreCase) || package.Tags.Contains(word, StringComparison.OrdinalIgnoreCase)))
            .ToList();
        return new
        {
            totalHits = found.Count,
            data = found.Take(int.Parse(asked["take"]!, System.Globalization.CultureInfo.InvariantCulture))
                .Select(package => new { id = package.Id, version = "1.0.0", title = package.Id, description = "", authors = new[] { "Tests" }, tags = package.Tags.Split(' '), versions = Array.Empty<object>() })
        };
    }
}
