using Naqel.Plugins;
using Naqel.Storage;

namespace Naqel.Data;

// The tables, one class each. JSON columns hold what's never queried, such as a transfer's progress and labels.

internal sealed class TransferRow
{
    // The order transfers were added in
    public long Position { get; set; }

    public string Id { get; set; } = "";

    public string Source { get; set; } = "";

    public string Destination { get; set; } = "";

    public string Engine { get; set; } = "";

    public string Resolver { get; set; } = "";

    public string? EngineTransferId { get; set; }

    public TransferStatus State { get; set; }

    public DateTimeOffset Added { get; set; }

    public DateTimeOffset? Completed { get; set; }

    public string Progress { get; set; } = "";

    public string Limits { get; set; } = "";

    public TransferWriteMode WriteMode { get; set; }

    public string Settings { get; set; } = "";

    public string Labels { get; set; } = "";

    public string Data { get; set; } = "";

    public string? Error { get; set; }
}

internal sealed class EngineStateRow
{
    public string TransferId { get; set; } = "";

    public string Key { get; set; } = "";

    public string Value { get; set; } = "";
}

internal sealed class SettingRow
{
    public string Scope { get; set; } = "";

    public string Key { get; set; } = "";

    // Encrypted when the setting is secret
    public string Value { get; set; } = "";

    public bool Secret { get; set; }
}

internal sealed class SecretRow
{
    public string Scope { get; set; } = "";

    public string Key { get; set; } = "";

    // Always encrypted
    public string Value { get; set; } = "";
}

internal sealed class LocationRow
{
    // The order locations were added in
    public long Position { get; set; }

    public string Name { get; set; } = "";

    public string Title { get; set; } = "";

    public string Kind { get; set; } = "";

    public string Settings { get; set; } = "";

    // The secret settings as JSON, encrypted
    public string? Secrets { get; set; }

    public int? MaxActiveTransfers { get; set; }
}

internal sealed class PluginEntryRow
{
    // The order entries were added in
    public long Position { get; set; }

    public string PluginId { get; set; } = "";

    public string Id { get; set; } = "";

    public string Kind { get; set; } = "";

    public string Name { get; set; } = "";

    public string Settings { get; set; } = "";

    // The secret settings as JSON, encrypted
    public string? Secrets { get; set; }
}
