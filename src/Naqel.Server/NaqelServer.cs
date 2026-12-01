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

    public static WebApplication Create(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);
        builder.Configuration.AddEnvironmentVariables("NAQEL_");

        // A server reaches files only through its storage locations
        builder.Services.AddSingleton(_ => new NaqelAppOptions
        {
            DataDirectory = builder.Configuration["Data"] is { Length: > 0 } data ? Path.GetFullPath(data) : DefaultDataDirectory,
            LocalFiles = false
        });
        builder.Services.AddSingleton<NaqelHost>();
        builder.Services.AddHostedService(services => services.GetRequiredService<NaqelHost>());
        builder.Services.AddSingleton<INaqel>(services => services.GetRequiredService<NaqelHost>().Naqel);

        builder.Services.ConfigureHttpJsonOptions(options => ServerJson.Apply(options.SerializerOptions));
        builder.Services.AddProblemDetails();
        builder.Services.AddExceptionHandler<ErrorHandler>();
        builder.Services.AddOpenApi(ApiVersion, options => options.AddDocumentTransformer((document, _, _) =>
        {
            document.Info.Title = "Naqel";
            document.Info.Description = "Everything the user can do with a Naqel Server.";
            return Task.CompletedTask;
        }));
        builder.Services.AddNaqelAccess();
        builder.Services.AddSignInLimit();
        builder.Services.AddSignalR(options => options.AddFilter<HubErrorFilter>())
            .AddJsonProtocol(options => ServerJson.Apply(options.PayloadSerializerOptions));

        var app = builder.Build();
        app.UseExceptionHandler();
        app.UseStatusCodePages();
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
        api.MapInteractions();
        api.MapAccounts();
        api.MapPlugins();
        api.MapSettings();
        api.MapAccess();
        app.MapHub<EventsHub>($"/api/{ApiVersion}/events");
        return app;
    }
}
