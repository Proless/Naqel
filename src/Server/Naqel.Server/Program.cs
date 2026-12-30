using Naqel.Application;
using Naqel.Server;

NaqelApp.SurvivePluginCrashes();
var app = NaqelServer.Create(args);
await app.RunAsync().ConfigureAwait(false);

/// <summary>
/// The server's entry point, which its tests start through <c>WebApplicationFactory</c>.
/// </summary>
public partial class Program;
