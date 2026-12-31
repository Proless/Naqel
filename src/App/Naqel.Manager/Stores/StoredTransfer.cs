using Naqel.Plugins;

namespace Naqel.Manager;

/// <summary>
/// A transfer as the transfer store keeps it: what the manager knows about it, and the engine's id for it.
/// </summary>
/// <param name="Transfer">The transfer, with its state, progress, labels and data</param>
/// <param name="EngineTransferId">The engine's own id for the transfer, or <c>null</c> before the engine started it</param>
public sealed record StoredTransfer(TransferInfo Transfer, string? EngineTransferId);
