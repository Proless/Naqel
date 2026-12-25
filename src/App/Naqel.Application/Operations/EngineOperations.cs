using Naqel.Contracts;
using Naqel.Plugins;

namespace Naqel.Application;

internal sealed class EngineOperations(NaqelApp app) : IEngineOperations
{
    // The engines as the manager has them now, each with the plugin it comes from
    public Task<IReadOnlyList<EngineInfo>> ListAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<EngineInfo>>([.. app.Manager.Engines.Select(engine => new EngineInfo(engine.Name, engine.Title)
        {
            Capabilities = engine.Capabilities,
            Facts = FactsOf(engine),
            PluginId = app.PluginIdOf(registrations => registrations.Engines.Contains(engine))
        })]);

    // An engine's facts, or none when it fails to say, which mustn't stop the others' or the jobs' progress
    internal static IReadOnlyList<EngineFact> FactsOf(ITransferEngine engine)
    {
        try
        {
            return engine.Facts;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return [];
        }
    }
}
