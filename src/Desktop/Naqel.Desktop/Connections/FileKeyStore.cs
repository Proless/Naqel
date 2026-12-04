using System.Security.Cryptography;
using System.Text.Json;
using Naqel.Data;

namespace Naqel.Desktop.Connections;

/// <summary>
/// The keys in <c>server-keys.json</c> in the data folder, each encrypted as Naqel's own secrets are, with the data
/// folder's keys: on Windows, Windows encrypts those for the user; elsewhere, the data folder's permissions protect
/// them. Where Linux has no keyring, this is where the keys go.
/// </summary>
internal sealed class FileKeyStore(string dataDirectory, ISecretProtector? protector = null) : IKeyStore
{
    public const string FileName = "server-keys.json";

    private readonly string _path = Path.Combine(dataDirectory, FileName);
    private readonly ISecretProtector _protector = protector ?? new DataProtectionSecretProtector(Path.Combine(dataDirectory, "keys"));
    private readonly Lock _lock = new();

    public string Where => OperatingSystem.IsWindows()
        ? "a file in Naqel's data folder, encrypted for your Windows account"
        : "a file in Naqel's data folder, encrypted with keys the folder keeps, as this system has no keyring";

    public Task<string?> GetAsync(string connectionId, CancellationToken cancellationToken = default)
    {
        lock (_lock)
        {
            if (!Read().TryGetValue(connectionId, out var protectedKey))
            {
                return Task.FromResult<string?>(null);
            }
            try
            {
                return Task.FromResult<string?>(_protector.Unprotect(protectedKey));
            }
            catch (CryptographicException)
            {
                // Its key is gone, as after copying the data folder to another computer: the server asks to sign in again
                return Task.FromResult<string?>(null);
            }
        }
    }

    public Task SetAsync(string connectionId, string label, string key, CancellationToken cancellationToken = default)
    {
        lock (_lock)
        {
            var keys = Read();
            keys[connectionId] = _protector.Protect(key);
            Write(keys);
        }
        return Task.CompletedTask;
    }

    public Task RemoveAsync(string connectionId, CancellationToken cancellationToken = default)
    {
        lock (_lock)
        {
            var keys = Read();
            if (keys.Remove(connectionId))
            {
                Write(keys);
            }
        }
        return Task.CompletedTask;
    }

    private Dictionary<string, string> Read()
    {
        if (!File.Exists(_path))
        {
            return [];
        }
        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(_path)) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private void Write(Dictionary<string, string> keys)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var temporary = _path + ".new";
        File.WriteAllText(temporary, JsonSerializer.Serialize(keys));
        File.Move(temporary, _path, overwrite: true);
    }
}
