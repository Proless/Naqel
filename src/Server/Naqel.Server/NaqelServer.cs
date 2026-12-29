using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.SignalR;
using Naqel.Application;
using Naqel.Contracts;
using Naqel.Server.Access;
using Naqel.Server.Api;

namespace Naqel.Server;

/// <summary>
/// Builds the server: Naqel in-process on its data folder, its contracts as a REST API under <c>/api/v1</c>, their
/// events as a SignalR stream, the API's OpenAPI description, and its optional password and API keys.
/// </summary>
internal static class NaqelServer
{
    /// <summary>The API's version, the first part of every operation's path.</summary>
    public const string ApiVersion = "v1";

    /// <summary>
    /// The data folder when none is set with <c>--data</c> or <c>NAQEL_DATA</c>.
    /// </summary>
    public static string DefaultDataDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Naqel Server");

    /// <summary>
    /// Naqel's options from the configuration: the data folder (<c>Data</c>), the plugin catalog's sources until the
    /// user changes them (<c>PluginSources</c>, such as <c>NAQEL_PLUGINSOURCES__0</c>), the folder of plugins that come
    /// with the server (<c>BundledPlugins</c>, <c>plugins</c> next to it unless set), a folder made the
    /// <c>downloads</c> location on the first start (<c>DefaultLocation</c>), and the folder
    /// transfers work in, the most they may have there and what it's used for, until the user changes them (<c>WorkFolder</c>,
    /// <c>WorkFolderLimit</c>, <c>WorkFolderUse</c>). A server reaches files only through its storage locations.
    /// </summary>
    /// <exception cref="InvalidOperationException">The configuration has a limit that isn't a size, or a use there isn't</exception>
    public static NaqelAppOptions Options(IConfiguration configuration)
    {
        var data = configuration["Data"] is { Length: > 0 } folder ? Path.GetFullPath(folder) : DefaultDataDirectory;
        var bundled = configuration["BundledPlugins"] is { Length: > 0 } plugins ? Path.GetFullPath(plugins) : Path.Combine(AppContext.BaseDirectory, "plugins");
        var location = configuration["DefaultLocation"] is { Length: > 0 } downloads ? downloads : null;
        var sources = configuration.GetSection("PluginSources").Get<string[]>() is { Length: > 0 } addresses ? addresses.Select(NaqelAppOptions.SourceAt) : new NaqelAppOptions { DataDirectory = data }.DefaultPluginSources;
        return new NaqelAppOptions
        {
            DataDirectory = data,
            LocalFiles = false,
            DefaultPluginSources = [.. sources],
            BundledPlugins = bundled,
            DefaultLocation = location,
            WorkFolder = configuration["WorkFolder"] is { Length: > 0 } work ? Path.GetFullPath(work) : null,
            WorkFolderLimit = configuration["WorkFolderLimit"] is { Length: > 0 } limit
                ? ByteSize.TryParse(limit, out var bytes) ? bytes : throw new InvalidOperationException($"WorkFolderLimit (NAQEL_WORKFOLDERLIMIT) is \"{limit}\", which isn't a size, such as 500GB, or 0 for no limit")
                : null,
            WorkFolderUse = configuration["WorkFolderUse"] is not { Length: > 0 } use || use.Equals("when-needed", StringComparison.OrdinalIgnoreCase) ? WorkFolderUse.WhenNeeded
                : use.Equals("when-there-is-room", StringComparison.OrdinalIgnoreCase) ? WorkFolderUse.WhenThereIsRoom
                : throw new InvalidOperationException($"WorkFolderUse (NAQEL_WORKFOLDERUSE) is \"{use}\", which is neither when-needed nor when-there-is-room")
        };
    }

    private static bool IsWritingOpenApiDescription =>
        System.Reflection.Assembly.GetEntryAssembly()?.GetName().Name == "GetDocument.Insider";

    /// <summary>
    /// The server as it runs on its own: Naqel on the data folder its configuration names, started and stopped with it.
    /// </summary>
    public static WebApplication Create(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);
        builder.Configuration.AddEnvironmentVariables("NAQEL_");

        builder.Services.AddSingleton(_ => Options(builder.Configuration));
        builder.Services.AddSingleton<NaqelHost>();
        // The build runs the server to write its OpenAPI description, without starting Naqel on a data folder
        if (!IsWritingOpenApiDescription)
        {
            builder.Services.AddHostedService(services => services.GetRequiredService<NaqelHost>());
        }
        builder.Services.AddSingleton<INaqel>(services => services.GetRequiredService<NaqelHost>().Naqel);
        return Build(builder, keepKeys: !IsWritingOpenApiDescription, desktop: null);
    }

    /// <summary>
    /// The desktop app's own API, for its window: Naqel as the app runs it, which stays the app's to stop, on the
    /// loopback address only, with only <c>127.0.0.1</c> taken as the host, and only the window signed in.
    /// </summary>
    /// <param name="app">Naqel, as the desktop app runs it</param>
    /// <param name="options">What it was started with</param>
    /// <param name="webRoot">The web UI's files</param>
    /// <param name="desktop">Who may use it: the window</param>
    public static WebApplication CreateForDesktop(INaqel app, NaqelAppOptions options, string webRoot, DesktopAccess desktop)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            Args = [],
            ApplicationName = typeof(NaqelServer).Assembly.GetName().Name,
            ContentRootPath = AppContext.BaseDirectory,
            WebRootPath = webRoot,
            EnvironmentName = Environments.Production
        });
        // A port the system picks; the window is told it. Another host, such as a name that's made to point here by a
        // page elsewhere, is refused
        builder.WebHost.UseKestrel(kestrel => kestrel.Listen(System.Net.IPAddress.Loopback, 0));
        // Nothing from the server's own configuration, such as its appsettings.json, which comes along in the app's folder
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection([new("AllowedHosts", "127.0.0.1")]);
        builder.Logging.SetMinimumLevel(LogLevel.Warning);

        builder.Services.AddSingleton(options);
        builder.Services.AddSingleton(app);
        return Build(builder, keepKeys: false, desktop);
    }

    private static WebApplication Build(WebApplicationBuilder builder, bool keepKeys, DesktopAccess? desktop)
    {
        builder.Services.ConfigureHttpJsonOptions(options => ServerJson.Apply(options.SerializerOptions));
        builder.Services.AddProblemDetails();
        // A request the API can't read throws in production too, so it's answered with the contracts' InvalidArgument
        builder.Services.Configure<Microsoft.AspNetCore.Routing.RouteHandlerOptions>(options => options.ThrowOnBadRequest = true);
        builder.Services.AddExceptionHandler<ErrorHandler>();
        builder.Services.AddOpenApi(ApiVersion, options =>
        {
            options.AddDocumentTransformer((document, _, _) =>
            {
                document.Info.Title = "Naqel";
                document.Info.Description = "Everything the user can do with a Naqel Server.";
                DescriptionLines.MakeAlike(document);
                return Task.CompletedTask;
            });
            // Sets, such as a job's labels, are written as arrays, links as strings, in lists too, and the values of a
            // plugin's settings, the only Dictionary the API reads, may be null, for a setting's default, which the
            // description can't tell from the type alone; and each kind of a type of several, such as a view's blocks,
            // always says which it is
            options.AddSchemaTransformer((schema, context, _) =>
            {
                if (context.JsonTypeInfo.Type == typeof(IReadOnlySet<string>))
                {
                    schema.Type = Microsoft.OpenApi.JsonSchemaType.Array;
                    schema.Items = new Microsoft.OpenApi.OpenApiSchema { Type = Microsoft.OpenApi.JsonSchemaType.String };
                }
                else if (context.JsonTypeInfo.Type == typeof(IReadOnlyList<Uri>))
                {
                    schema.Items = new Microsoft.OpenApi.OpenApiSchema { Type = Microsoft.OpenApi.JsonSchemaType.String };
                }
                else if (context.JsonTypeInfo.Type == typeof(Uri))
                {
                    schema.Type = context.JsonPropertyInfo is { IsGetNullable: true }
                        ? Microsoft.OpenApi.JsonSchemaType.String | Microsoft.OpenApi.JsonSchemaType.Null
                        : Microsoft.OpenApi.JsonSchemaType.String;
                }
                else if (context.JsonTypeInfo.Type == typeof(Dictionary<string, string>))
                {
                    schema.AdditionalProperties = new Microsoft.OpenApi.OpenApiSchema
                    {
                        Type = Microsoft.OpenApi.JsonSchemaType.String | Microsoft.OpenApi.JsonSchemaType.Null,
                    };
                }
                else if (context.JsonTypeInfo.Type.BaseType?.GetCustomAttributes(typeof(System.Text.Json.Serialization.JsonPolymorphicAttribute), inherit: false).Length > 0
                    && schema.Properties?.ContainsKey("type") == true)
                {
                    schema.Required ??= new HashSet<string>(StringComparer.Ordinal);
                    schema.Required.Add("type");
                }
                return Task.CompletedTask;
            });
        });
        builder.Services.AddNaqelAccess(keepKeys, desktop);
        builder.Services.AddSignInLimit();
        var proxies = TrustedProxies.Of(builder.Configuration["TrustedProxies"]);
        // Only then, as options that name none trust everyone
        if (proxies.Any)
        {
            builder.Services.Configure<ForwardedHeadersOptions>(proxies.Apply);
        }
        builder.Services.AddSignalR(options => options.AddFilter<HubErrorFilter>())
            .AddJsonProtocol(options => ServerJson.Apply(options.PayloadSerializerOptions));

        var app = builder.Build();
        // First, so everything after it knows who asks
        if (proxies.Any)
        {
            app.UseForwardedHeaders();
        }
        app.UseBrowserGuard();
        app.UseExceptionHandler();
        app.UseStatusCodePages();

        app.UseWebFiles();
        app.UseAuthentication();
        app.UseAuthorization();
        app.UseRateLimiter();

        // Open to anyone, so a client learns what the server is and how to sign in before it has
        app.MapOpenApi("/api/openapi/{documentName}.json").AllowAnonymous();
        app.MapGet("/api/info", (INaqel naqel, CancellationToken cancellationToken) => naqel.GetInfoAsync(cancellationToken))
            .AllowAnonymous().WithName("GetInfo").WithTags("Info")
            .WithSummary("Which Naqel this is: its version, and the versions of the contracts it supports.");

        var api = app.MapGroup("/api/" + ApiVersion);
        api.MapJobs();
        api.MapLocations();
        api.MapPrompts();
        api.MapAccounts();
        api.MapPlugins();
        api.MapSettings();
        api.MapEngines();
        api.MapResolvers();
        api.MapDeviceFiles();
        api.MapAccess();
        app.MapHub<EventsHub>($"/api/{ApiVersion}/events");

        // An address under /api that's no operation is a problem, not the web UI's page
        app.MapFallback("/api/{**rest}", () => TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, detail: "There's no such operation in Naqel's API"))
            .AllowAnonymous().ExcludeFromDescription();
        // Every other address is one of the web UI's own, which it shows itself; its page is never kept, so a new
        // version shows at once. None of them ends as a file's name does, with a dot in its last part
        var page = new StaticFileOptions { OnPrepareResponse = file => file.Context.Response.Headers.CacheControl = "no-cache" };
        app.MapFallbackToFile("index.html", page).AllowAnonymous().WithMetadata(new HttpMethodMetadata(["GET", "HEAD"]));
        return app;
    }
}
