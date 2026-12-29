using System;

namespace Naqel.Plugins;

/// <summary>
/// Thrown by <see cref="StorageKind.Prepare"/> where a setting left empty has a value the user has to confirm first, such as
/// the host key of an SSH server, which nothing vouches for: the UIs show the value, and once it's confirmed, send the
/// settings again with it. Throw it before anything secret is sent.
/// </summary>
/// <param name="key">The setting's key, one of the kind's <see cref="StorageKind.Settings"/></param>
/// <param name="value">The value to confirm</param>
/// <param name="message">What to confirm, for whoever has no UI for it</param>
public sealed class SettingConfirmationException(string key, string value, string message) : ArgumentException(message)
{
    /// <summary>The key of the setting to confirm.</summary>
    public string Key { get; } = key;

    /// <summary>The value to confirm.</summary>
    public string Value { get; } = value;
}
