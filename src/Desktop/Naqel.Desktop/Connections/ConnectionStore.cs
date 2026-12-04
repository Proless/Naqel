using System.Text.Json;

namespace Naqel.Desktop.Connections;

/// <summary>
/// The servers the user added, in the order they were added, kept in <c>connections.json</c> in the data folder;
/// written whole, through a file beside it, so a crash leaves the old list or the new one.
/// </summary>
internal sealed class ConnectionStore(string dataDirectory)
{
    public const string FileName = "connections.json";

    /// <summary>The file with the id of the server shown last, if it wasn't this computer.</summary>
    public const string CurrentFileName = "current-connection";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    private readonly string _path = Path.Combine(dataDirectory, FileName);
    private readonly string _currentPath = Path.Combine(dataDirectory, CurrentFileName);
    private readonly Lock _lock = new();

    /// <summary>The servers, as kept; none when nothing was added, or what's kept can't be read.</summary>
    public IReadOnlyList<ServerConnection> List()
    {
        lock (_lock)
        {
            if (!File.Exists(_path))
            {
                return [];
            }
            try
            {
                return JsonSerializer.Deserialize<List<ServerConnection>>(File.ReadAllText(_path), Json) ?? [];
            }
            catch (JsonException)
            {
                return [];
            }
        }
    }

    /// <summary>Adds a server, or replaces the one with its id.</summary>
    public void Save(ServerConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        Change(list =>
        {
            var index = list.FindIndex(each => each.Id == connection.Id);
            if (index >= 0)
            {
                list[index] = connection;
            }
            else
            {
                list.Add(connection);
            }
        });
    }

    /// <summary>The id of the server shown last, so the app opens it again; <c>null</c> for this computer.</summary>
    public string? CurrentId
    {
        get
        {
            lock (_lock)
            {
                return File.Exists(_currentPath) && File.ReadAllText(_currentPath).Trim() is { Length: > 0 } id ? id : null;
            }
        }
        set
        {
            lock (_lock)
            {
                if (value == null)
                {
                    if (File.Exists(_currentPath))
                    {
                        File.Delete(_currentPath);
                    }
                }
                else
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(_currentPath)!);
                    File.WriteAllText(_currentPath, value);
                }
            }
        }
    }

    /// <summary>Forgets a server; nothing happens for one not kept.</summary>
    public void Remove(string id) => Change(list => list.RemoveAll(each => each.Id == id));

    private void Change(Action<List<ServerConnection>> change)
    {
        lock (_lock)
        {
            var list = List().ToList();
            change(list);
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var temporary = _path + ".new";
            File.WriteAllText(temporary, JsonSerializer.Serialize(list, Json));
            File.Move(temporary, _path, overwrite: true);
        }
    }
}
