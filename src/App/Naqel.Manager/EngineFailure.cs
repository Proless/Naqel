using Naqel.Plugins;

namespace Naqel.Manager;

/// <summary>
/// An engine that couldn't start, and why.
/// </summary>
/// <param name="Engine">The engine</param>
/// <param name="Reason">What starting it threw</param>
public sealed record EngineFailure(ITransferEngine Engine, Exception Reason);
