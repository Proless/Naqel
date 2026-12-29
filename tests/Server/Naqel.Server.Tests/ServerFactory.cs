using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Naqel.Application;
using Naqel.Contracts;

namespace Naqel.Server.Tests;

/// <summary>
/// The server in-process, on Naqel with the options a test gives it.
/// </summary>
internal sealed class ServerFactory(NaqelAppOptions options) : WebApplicationFactory<Program>
{
    /// <summary>A server on a data folder of its own, with what a test builds in, as a server runs: without local files.</summary>
    public ServerFactory(string data, params BuiltInPlugin[] builtIns) : this(Options(data, builtIns))
    {
    }

    private static NaqelAppOptions Options(string data, BuiltInPlugin[] builtIns)
    {
        var options = new NaqelAppOptions
        {
            DataDirectory = data,
            LocalFiles = false,
            DefaultPluginSources = [],
            ProgressInterval = TimeSpan.FromMilliseconds(20),
            Version = "1.2.3-test"
        };
        foreach (var builtIn in builtIns)
        {
            options.BuiltIns.Add(builtIn);
        }
        return options;
    }

    /// <summary>The password in the server's configuration, as <c>--password</c> sets it, or <c>null</c>.</summary>
    public string? Password { get; init; }

    /// <summary>The hosts it's taken as, as <c>NAQEL_ALLOWEDHOSTS</c> sets them, or <c>null</c>.</summary>
    public string? AllowedHosts { get; init; }

    /// <summary>The proxies whose word is taken, as <c>NAQEL_TRUSTEDPROXIES</c> names them, or <c>null</c>.</summary>
    public string? TrustedProxies { get; init; }

    /// <summary>The address every request comes from, or <c>null</c> for none, as requests in this process have.</summary>
    public System.Net.IPAddress? From { get; init; }

    /// <summary>The folder the web UI is served from, instead of the server's own <c>wwwroot</c>, or <c>null</c>.</summary>
    public string? WebRoot { get; init; }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // As in production, and with a web root of the test's own, not whatever web UI was built into the project
        builder.UseEnvironment("Production");
        builder.UseWebRoot(WebRoot ?? Directory.CreateDirectory(options.DataDirectory + "-web").FullName);
        if (Password != null)
        {
            builder.UseSetting("Password", Password);
        }
        if (AllowedHosts != null)
        {
            builder.UseSetting("AllowedHosts", AllowedHosts);
        }
        if (TrustedProxies != null)
        {
            builder.UseSetting("TrustedProxies", TrustedProxies);
        }
        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton(options);
            if (From != null)
            {
                services.AddSingleton<IStartupFilter>(new ComesFrom(From));
            }
        });
    }

    private sealed class ComesFrom(System.Net.IPAddress address) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((context, following) =>
            {
                context.Connection.RemoteIpAddress = address;
                return following(context);
            });
            next(app);
        };
    }

    /// <summary>The app the server runs.</summary>
    public NaqelApp App => (NaqelApp)Services.GetRequiredService<INaqel>();

    /// <summary>A client for the API, under <c>/api/v1/</c>.</summary>
    public HttpClient Api()
    {
        var client = CreateClient();
        client.BaseAddress = new Uri(client.BaseAddress!, "api/v1/");
        return client;
    }

    /// <summary>A connection to the events hub, started.</summary>
    public async Task<HubConnection> EventsAsync()
    {
        var connection = new HubConnectionBuilder()
            .WithUrl(new Uri(Server.BaseAddress, "api/v1/events"), options =>
            {
                options.HttpMessageHandlerFactory = _ => Server.CreateHandler();
                options.Transports = HttpTransportType.LongPolling;
            })
            .AddJsonProtocol(options =>
            {
                foreach (var converter in NaqelJson.Options.Converters)
                {
                    options.PayloadSerializerOptions.Converters.Add(converter);
                }
            })
            .Build();
        await connection.StartAsync(TestContext.Current.CancellationToken);
        return connection;
    }
}

internal static class Json
{
    public static Task<T?> ReadAsync<T>(this HttpResponseMessage response) =>
        response.Content.ReadFromJsonAsync<T>(NaqelJson.Options, TestContext.Current.CancellationToken);

    public static Task<HttpResponseMessage> PostAsync<T>(this HttpClient client, string path, T value) =>
        client.PostAsJsonAsync(path, value, NaqelJson.Options, TestContext.Current.CancellationToken);

    public static Task<HttpResponseMessage> PutAsync<T>(this HttpClient client, string path, T value) =>
        client.PutAsJsonAsync(path, value, NaqelJson.Options, TestContext.Current.CancellationToken);

    public static async Task<T> GetAsync<T>(this HttpClient client, string path)
    {
        using var response = await client.GetAsync(new Uri(path, UriKind.Relative), TestContext.Current.CancellationToken);
        response.EnsureSuccessStatusCode();
        return (await response.ReadAsync<T>())!;
    }

    public static async Task<JsonElement> ProblemAsync(this HttpResponseMessage response)
    {
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        return await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
    }
}
