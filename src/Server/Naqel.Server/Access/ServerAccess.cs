using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Naqel.Application;
using Naqel.Contracts;

namespace Naqel.Server.Access;

/// <summary>
/// Who may use the server: its optional password and its API keys, kept in <c>server-access.json</c> in the data
/// folder as hashes only. Without a password the server is open; with one, every request needs it (through a
/// sign-in cookie) or a valid API key. A password in the configuration (<c>--password</c>, <c>NAQEL_PASSWORD</c>) is
/// the one the server starts with: it becomes the stored password when the server first starts with it, and again
/// whenever it differs from the one last taken from there, so the API changes it as any other until then.
/// </summary>
/// <remarks>
/// A forgotten password is reset by starting the server with another in the configuration, or by stopping it and
/// deleting <c>server-access.json</c>, which also forgets the API keys.
/// </remarks>
internal sealed class ServerAccess
{
    public const string FileName = "server-access.json";

    /// <summary>What an API key starts with, so it's recognised as Naqel's, such as by secret scanners.</summary>
    public const string KeyPrefix = "naqel_";

    public const int MinPasswordLength = 8;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    private readonly Lock _lock = new();
    private readonly string _path;
    private readonly TimeProvider _time;
    private State _state;

    public ServerAccess(NaqelAppOptions options, IConfiguration configuration)
    {
        _path = Path.Combine(options.DataDirectory, FileName);
        _time = options.TimeProvider;
        _state = File.Exists(_path) ? JsonSerializer.Deserialize<State>(File.ReadAllText(_path), Json) ?? new State() : new State();
        TakeConfiguredPassword(configuration["Password"] is { Length: > 0 } password ? password : null);
    }

    /// <summary>Whether the server needs a password or an API key.</summary>
    public bool PasswordSet => Current.Password != null;

    /// <summary>
    /// Changes with every new password, so sign-ins made with an earlier one end.
    /// </summary>
    public string PasswordStamp => Current.PasswordStamp ?? "";

    private State Current
    {
        get
        {
            lock (_lock)
            {
                return _state;
            }
        }
    }

    public bool CheckPassword(string password) => Current.Password is { } stored && PasswordHash.Parse(stored).Matches(password);

    /// <summary>
    /// Sets, changes or, with <c>null</c>, removes the password. Once there's one, changing it needs it.
    /// </summary>
    public void SetPassword(string? currentPassword, string? password)
    {
        if (PasswordSet && (currentPassword == null || !CheckPassword(currentPassword)))
        {
            throw AccessErrors.Create(NaqelErrorCode.InvalidArgument, "access.currentWrong");
        }
        if (password != null && password.Length < MinPasswordLength)
        {
            throw AccessErrors.Create(NaqelErrorCode.InvalidArgument, "access.passwordTooShort", ("count", MinPasswordLength));
        }
        var hash = password == null ? null : PasswordHash.Create(password).ToString();
        Update(state => state with { Password = hash, PasswordStamp = hash == null ? null : NewStamp() });
    }

    // The configuration's password replaces the stored one when it's new: on the first start with it, or when it
    // differs from the one taken last, so changing it there resets a password the API set since. Without one, the
    // server forgets which it took, so the same one given again is taken again.
    private void TakeConfiguredPassword(string? password)
    {
        if (password == null)
        {
            if (_state.ConfiguredPassword != null)
            {
                Update(state => state with { ConfiguredPassword = null });
            }
        }
        else if (_state.ConfiguredPassword is not { } taken || !PasswordHash.Parse(taken).Matches(password))
        {
            var hash = PasswordHash.Create(password).ToString();
            Update(state => state with { Password = hash, PasswordStamp = NewStamp(), ConfiguredPassword = hash });
        }
    }

    private static string NewStamp() => Convert.ToHexString(RandomNumberGenerator.GetBytes(16));

    public IReadOnlyList<ApiKeyInfo> ListKeys() => [.. Current.Keys.Select(key => key.Info)];

    /// <summary>
    /// Makes an API key. The key itself is returned only here; the server keeps its hash.
    /// </summary>
    public NewApiKey CreateKey(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 100)
        {
            throw AccessErrors.Create(NaqelErrorCode.InvalidArgument, "access.keyName");
        }
        var key = KeyPrefix + Base64Url(RandomNumberGenerator.GetBytes(32));
        var info = new ApiKeyInfo(Base64Url(RandomNumberGenerator.GetBytes(9)), name.Trim(), _time.GetUtcNow());
        Update(state => state with { Keys = [.. state.Keys, new StoredKey(info, HashOf(key))] });
        return new NewApiKey(info.Id, info.Name, info.Created, key);
    }

    public void RemoveKey(string id)
    {
        var found = false;
        Update(state =>
        {
            found = state.Keys.Any(key => key.Info.Id == id);
            return state with { Keys = [.. state.Keys.Where(key => key.Info.Id != id)] };
        });
        if (!found)
        {
            throw AccessErrors.Create(NaqelErrorCode.NotFound, "access.keyNotFound", ("id", id));
        }
    }

    /// <summary>The key's details if it's one of the server's, or <c>null</c>.</summary>
    public ApiKeyInfo? FindKey(string key)
    {
        if (!key.StartsWith(KeyPrefix, StringComparison.Ordinal))
        {
            return null;
        }
        var hash = HashOf(key);
        return Current.Keys.FirstOrDefault(stored => CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(stored.Hash), Encoding.ASCII.GetBytes(hash)))?.Info;
    }

    // Keys are long and random, so a plain hash keeps them safe; passwords get a slow one
    private static string HashOf(string key) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private void Update(Func<State, State> change)
    {
        lock (_lock)
        {
            var changed = change(_state);
            // Written whole and then moved over the old file, so a crash leaves one or the other
            var temporary = _path + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(changed, Json));
            File.Move(temporary, _path, overwrite: true);
            _state = changed;
        }
    }

    private sealed record State
    {
        public string? Password { get; init; }

        public string? PasswordStamp { get; init; }

        /// <summary>The configuration's password the server took last, hashed, or <c>null</c>.</summary>
        public string? ConfiguredPassword { get; init; }

        public IReadOnlyList<StoredKey> Keys { get; init; } = [];
    }

    private sealed record StoredKey(ApiKeyInfo Info, string Hash);

    /// <summary>A password hashed with PBKDF2 and SHA-256, written as <c>pbkdf2-sha256$iterations$salt$hash</c>.</summary>
    private sealed record PasswordHash(int Iterations, byte[] Salt, byte[] Hash)
    {
        private const int DefaultIterations = 600_000;

        public static PasswordHash Create(string password)
        {
            var salt = RandomNumberGenerator.GetBytes(16);
            return new PasswordHash(DefaultIterations, salt, Derive(password, salt, DefaultIterations));
        }

        public static PasswordHash Parse(string text)
        {
            var parts = text.Split('$');
            return parts is ["pbkdf2-sha256", var iterations, var salt, var hash]
                ? new PasswordHash(int.Parse(iterations, System.Globalization.CultureInfo.InvariantCulture), Convert.FromBase64String(salt), Convert.FromBase64String(hash))
                : throw new InvalidDataException($"The password in {FileName} isn't one Naqel wrote");
        }

        public bool Matches(string password) => CryptographicOperations.FixedTimeEquals(Derive(password, Salt, Iterations), Hash);

        public override string ToString() =>
            string.Create(System.Globalization.CultureInfo.InvariantCulture, $"pbkdf2-sha256${Iterations}${Convert.ToBase64String(Salt)}${Convert.ToBase64String(Hash)}");

        private static byte[] Derive(string password, byte[] salt, int iterations) =>
            Rfc2898DeriveBytes.Pbkdf2(password, salt, iterations, HashAlgorithmName.SHA256, 32);
    }
}

/// <summary>
/// One of the server's API keys, without the key itself.
/// </summary>
/// <param name="Id">Its id, for removing it</param>
/// <param name="Name">What it's for, such as the app that uses it</param>
/// <param name="Created">When it was made</param>
internal sealed record ApiKeyInfo(string Id, string Name, DateTimeOffset Created);

/// <summary>
/// A new API key, with the key itself, which is shown only this once.
/// </summary>
/// <param name="Id">Its id, for removing it</param>
/// <param name="Name">What it's for</param>
/// <param name="Created">When it was made</param>
/// <param name="Key">The key, sent as <c>Authorization: Bearer</c></param>
internal sealed record NewApiKey(string Id, string Name, DateTimeOffset Created, string Key);
