namespace Naqel.Manager;

/// <summary>
/// What went wrong last in a loaded plugin's code, which Naqel went on without.
/// </summary>
/// <param name="At">When</param>
/// <param name="Doing">What Naqel had it do, such as <c>CanHandle</c></param>
/// <param name="Reason">What it said</param>
public sealed record PluginFault(DateTimeOffset At, string Doing, string Reason);
