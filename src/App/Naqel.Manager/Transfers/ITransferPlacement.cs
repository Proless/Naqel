using Naqel.Plugins;

namespace Naqel.Manager;

/// <summary>
/// Says where a transfer goes that was added for the rules to place (<see cref="TransferInfo.ByRules"/>), once its engine knows
/// what it holds.
/// </summary>
public interface ITransferPlacement
{
    /// <summary>
    /// Where <paramref name="transfer"/> goes, or <c>null</c> to leave it where it goes already. It's asked while the transfer runs,
    /// from any thread, and only once.
    /// </summary>
    /// <param name="transfer">The transfer</param>
    /// <param name="engine">The engine that runs it, which may not save everywhere</param>
    /// <param name="content">What it holds</param>
    Uri? Place(TransferInfo transfer, ITransferEngine engine, TransferContent content);
}
