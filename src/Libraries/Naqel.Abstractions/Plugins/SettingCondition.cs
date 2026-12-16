namespace Naqel.Plugins;

/// <summary>
/// When a setting applies: while another setting of the same set has one of some values, such as a token while the
/// authentication is <c>bearer</c>.
/// </summary>
/// <param name="Key">The other setting's key</param>
/// <param name="Values">The values it applies for</param>
public sealed record SettingCondition(string Key, IReadOnlyList<string> Values);
