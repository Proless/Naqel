using Naqel.Contracts;
using Naqel.Plugins;

namespace Naqel.Application;

internal sealed class EngineOperations(NaqelApp app) : IEngineOperations
{
    public Task<IReadOnlyList<EngineInfo>> ListAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(app.EngineInfos());
}
