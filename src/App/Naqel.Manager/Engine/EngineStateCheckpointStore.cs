using Naqel.Plugins;

namespace Naqel.Manager;

/// <summary>
/// Keeps the checkpoint of one file's transfer in the engine state the manager provides, so it survives a restart with the transfer.
/// </summary>
internal sealed class EngineStateCheckpointStore(IEngineState state, string transferId, string key) : ICheckpointStore
{
    public async Task<TransferCheckpoint?> LoadAsync(CancellationToken cancellationToken)
    {
        var text = await state.GetAsync(transferId, key, cancellationToken).ConfigureAwait(false);
        if (text == null)
        {
            return null;
        }
        try
        {
            return TransferCheckpoint.Deserialize(text);
        }
        catch (FormatException)
        {
            // A checkpoint that can't be read is no help; the transfer starts over
            return null;
        }
    }

    public Task SaveAsync(TransferCheckpoint checkpoint, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(checkpoint);
        return state.SetAsync(transferId, key, checkpoint.Serialize(), cancellationToken);
    }

    public Task DeleteAsync(CancellationToken cancellationToken) => state.SetAsync(transferId, key, null, cancellationToken);
}
