using Naqel.Plugins;

namespace Naqel.Manager;

/// <summary>
/// A transfer that <see cref="TransferManager"/> checked, and that can be added (<see cref="TransferManager.AddManyAsync"/>).
/// </summary>
public sealed class PreparedTransfer
{
    internal PreparedTransfer(TransferInfo info, ITransferEngine engine)
    {
        Info = info;
        Engine = engine;
    }

    /// <summary>The transfer as it will be, but for when it's added.</summary>
    internal TransferInfo Info { get; }

    /// <summary>The engine that will run it.</summary>
    internal ITransferEngine Engine { get; }
}
