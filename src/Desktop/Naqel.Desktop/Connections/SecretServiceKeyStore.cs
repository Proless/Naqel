using System.Text;
using Tmds.DBus.Protocol;
using Naqel.Desktop.Localization;

namespace Naqel.Desktop.Connections;

/// <summary>
/// The keys in the desktop's keyring on Linux, through the Secret Service over D-Bus (GNOME Keyring, KWallet): each an
/// item of the default collection, found by Naqel's attributes, its data folder and the connection's id, and labelled
/// for the user. A locked keyring asks the user to unlock it, as the system does (ADR-0020).
/// </summary>
internal sealed class SecretServiceKeyStore : IKeyStore, IDisposable
{
    private const string Service = "org.freedesktop.secrets";
    private const string ServicePath = "/org/freedesktop/secrets";
    private const string DefaultCollection = "/org/freedesktop/secrets/aliases/default";
    private const string ServiceInterface = "org.freedesktop.Secret.Service";
    private const string CollectionInterface = "org.freedesktop.Secret.Collection";
    private const string ItemInterface = "org.freedesktop.Secret.Item";
    private const string PromptInterface = "org.freedesktop.Secret.Prompt";
    private const string NoObject = "/";

    private readonly DBusConnection _connection;
    private readonly string _dataDirectory;
    private readonly SemaphoreSlim _session = new(1, 1);
    private string? _sessionPath;

    private SecretServiceKeyStore(DBusConnection connection, string dataDirectory)
    {
        _connection = connection;
        _dataDirectory = dataDirectory;
    }

    public string Where => Localizer.Format("servers.keysInKeyring");

    /// <summary>
    /// The keyring, when the session has one that answers; <c>null</c> otherwise, such as without a desktop session.
    /// </summary>
    public static async Task<SecretServiceKeyStore?> TryOpenAsync(string dataDirectory, string? address = null, CancellationToken cancellationToken = default)
    {
        address ??= Environment.GetEnvironmentVariable("DBUS_SESSION_BUS_ADDRESS");
        if (string.IsNullOrEmpty(address))
        {
            return null;
        }
        var connection = new DBusConnection(address);
        try
        {
            await connection.ConnectAsync().ConfigureAwait(false);
            var store = new SecretServiceKeyStore(connection, dataDirectory);
            await store.SessionAsync(cancellationToken).ConfigureAwait(false);
            return store;
        }
        catch (Exception ex) when (ex is DBusExceptionBase or IOException or System.Net.Sockets.SocketException)
        {
            connection.Dispose();
            return null;
        }
    }

    public async Task<string?> GetAsync(string connectionId, CancellationToken cancellationToken = default)
    {
        var items = await FindAsync(connectionId, cancellationToken).ConfigureAwait(false);
        if (items.Length == 0)
        {
            return null;
        }
        var session = await SessionAsync(cancellationToken).ConfigureAwait(false);
        return await CallAsync(items[0], ItemInterface, "GetSecret", "o", (ref MessageWriter writer) => writer.WriteObjectPath(session),
            static (message, _) =>
            {
                var reader = message.GetBodyReader();
                reader.AlignStruct();
                reader.ReadObjectPath();
                reader.ReadArrayOfByte();
                var value = reader.ReadArrayOfByte();
                return Encoding.UTF8.GetString(value);
            }).ConfigureAwait(false);
    }

    public async Task SetAsync(string connectionId, string label, string key, CancellationToken cancellationToken = default)
    {
        var session = await SessionAsync(cancellationToken).ConfigureAwait(false);
        await UnlockAsync([DefaultCollection], cancellationToken).ConfigureAwait(false);
        var attributes = AttributesOf(connectionId);
        var (item, prompt) = await CallAsync(DefaultCollection, CollectionInterface, "CreateItem", "a{sv}(oayays)b", (ref MessageWriter writer) =>
            {
                var properties = writer.WriteDictionaryStart();
                writer.WriteDictionaryEntryStart();
                writer.WriteString("org.freedesktop.Secret.Item.Label");
                writer.WriteVariantString(label);
                writer.WriteDictionaryEntryStart();
                writer.WriteString("org.freedesktop.Secret.Item.Attributes");
                writer.WriteVariant(new Dict<string, string>(attributes).AsVariantValue());
                writer.WriteDictionaryEnd(properties);
                writer.WriteStructureStart();
                writer.WriteObjectPath(session);
                writer.WriteArray(Array.Empty<byte>());
                writer.WriteArray(Encoding.UTF8.GetBytes(key));
                writer.WriteString("text/plain; charset=utf8");
                // Replaces the item with the same attributes
                writer.WriteBool(true);
            },
            static (message, _) =>
            {
                var reader = message.GetBodyReader();
                return (reader.ReadObjectPathAsString(), reader.ReadObjectPathAsString());
            }).ConfigureAwait(false);
        if (item == NoObject && prompt != NoObject)
        {
            await PromptAsync(prompt, cancellationToken).ConfigureAwait(false);
        }
    }

    public async Task RemoveAsync(string connectionId, CancellationToken cancellationToken = default)
    {
        foreach (var item in await FindAsync(connectionId, cancellationToken).ConfigureAwait(false))
        {
            var prompt = await CallAsync(item, ItemInterface, "Delete", null, null,
                static (message, _) => message.GetBodyReader().ReadObjectPathAsString()).ConfigureAwait(false);
            if (prompt != NoObject)
            {
                await PromptAsync(prompt, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    public void Dispose()
    {
        _connection.Dispose();
        _session.Dispose();
    }

    // What finds Naqel's key for a connection, and not another data folder's
    private Dictionary<string, string> AttributesOf(string connectionId) => new()
    {
        ["application"] = "naqel",
        ["naqel-data"] = _dataDirectory,
        ["naqel-connection"] = connectionId
    };

    // The items with the connection's key, unlocked
    private async Task<string[]> FindAsync(string connectionId, CancellationToken cancellationToken)
    {
        var attributes = AttributesOf(connectionId);
        var (unlocked, locked) = await CallAsync(ServicePath, ServiceInterface, "SearchItems", "a{ss}", (ref MessageWriter writer) =>
            {
                var start = writer.WriteDictionaryStart();
                foreach (var (name, value) in attributes)
                {
                    writer.WriteDictionaryEntryStart();
                    writer.WriteString(name);
                    writer.WriteString(value);
                }
                writer.WriteDictionaryEnd(start);
            },
            static (message, _) =>
            {
                var reader = message.GetBodyReader();
                return (Paths(reader.ReadArrayOfObjectPath()), Paths(reader.ReadArrayOfObjectPath()));
            }).ConfigureAwait(false);
        if (locked.Length > 0)
        {
            await UnlockAsync(locked, cancellationToken).ConfigureAwait(false);
        }
        return [.. unlocked, .. locked];
    }

    // Unlocks objects, asking the user when the keyring wants it
    private async Task UnlockAsync(string[] objects, CancellationToken cancellationToken)
    {
        var (_, prompt) = await CallAsync(ServicePath, ServiceInterface, "Unlock", "ao", (ref MessageWriter writer) =>
                writer.WriteArray(objects.Select(path => new ObjectPath(path)).ToArray()),
            static (message, _) =>
            {
                var reader = message.GetBodyReader();
                return (reader.ReadArrayOfObjectPath(), reader.ReadObjectPathAsString());
            }).ConfigureAwait(false);
        if (prompt != NoObject)
        {
            await PromptAsync(prompt, cancellationToken).ConfigureAwait(false);
        }
    }

    // Shows the keyring's own prompt, such as to unlock it, and waits until the user answers
    private async Task PromptAsync(string prompt, CancellationToken cancellationToken)
    {
        var completed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var watching = await _connection.WatchSignalAsync(Service, prompt, PromptInterface, "Completed",
            static (message, _) => message.GetBodyReader().ReadBool(),
            notification =>
            {
                if (notification.HasValue)
                {
                    completed.TrySetResult(notification.Value);
                }
                else if (notification.Exception is { } exception)
                {
                    completed.TrySetException(exception);
                }
            }, ObserverFlags.None, emitOnCapturedContext: false, state: null).ConfigureAwait(false);
        await CallAsync<bool>(prompt, PromptInterface, "Prompt", "s", (ref MessageWriter writer) => writer.WriteString(""),
            static (_, _) => true).ConfigureAwait(false);
        if (await completed.Task.WaitAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException(Localizer.Format("connections.keyringLocked"));
        }
    }

    // A session in which secrets go as they are, which the bus keeps to this connection
    private async Task<string> SessionAsync(CancellationToken cancellationToken)
    {
        await _session.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return _sessionPath ??= await CallAsync(ServicePath, ServiceInterface, "OpenSession", "sv", (ref MessageWriter writer) =>
                {
                    writer.WriteString("plain");
                    writer.WriteVariantString("");
                },
                static (message, _) =>
                {
                    var reader = message.GetBodyReader();
                    reader.ReadVariantValue();
                    return reader.ReadObjectPathAsString();
                }).ConfigureAwait(false);
        }
        finally
        {
            _session.Release();
        }
    }

    private delegate void Arguments(ref MessageWriter writer);

    private Task<T> CallAsync<T>(string path, string @interface, string member, string? signature, Arguments? arguments, MessageValueReader<T> reader)
    {
        MessageBuffer message;
        var writer = _connection.GetMessageWriter();
        try
        {
            writer.WriteMethodCallHeader(Service, path, @interface, member, signature, MessageFlags.None);
            arguments?.Invoke(ref writer);
            message = writer.CreateMessage();
        }
        finally
        {
            writer.Dispose();
        }
        return _connection.CallMethodAsync(message, reader, null);
    }

    private static string[] Paths(ObjectPath[] paths) => [.. paths.Select(path => path.ToString())];
}
