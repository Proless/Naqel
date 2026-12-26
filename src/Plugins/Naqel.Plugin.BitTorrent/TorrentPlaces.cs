using System.Text.Json;
using MonoTorrent;
using Naqel.Plugins;

namespace Naqel.Plugin.BitTorrent;

/// <summary>
/// Where a torrent's files are in the location its job saves to, by their places in the torrent: as MonoTorrent saves
/// them, a file into the job's folder and several into a folder of the torrent's name there, but for those the user moved,
/// which are kept in the engine state, as MonoTorrent doesn't keep them.
/// </summary>
internal sealed class TorrentPlaces(IEngineHost host)
{
    /// <summary>The engine state's key for the files the user moved, their paths in the location by their places.</summary>
    public const string Key = "places";

    /// <summary>The files' paths in the location, in the torrent's order, or none for a job that isn't in one.</summary>
    public async Task<IReadOnlyList<string>> OfAsync(JobRequest request, Torrent torrent, CancellationToken cancellationToken)
    {
        var moved = await MovedAsync(request.JobId, cancellationToken).ConfigureAwait(false);
        return [.. Usual(request.Destination, torrent).Select((path, place) => moved.GetValueOrDefault(place, path))];
    }

    /// <summary>Those of the files that aren't where MonoTorrent saves them, by their places, as full paths.</summary>
    public async Task<IReadOnlyDictionary<int, string>> ElsewhereAsync(JobRequest request, CancellationToken cancellationToken) =>
        (await MovedAsync(request.JobId, cancellationToken).ConfigureAwait(false)).ToDictionary(file => file.Key, file => FullPath(request.Destination, file.Value));

    /// <summary>Keeps where the files are after a move, and answers their full paths, in the torrent's order.</summary>
    public async Task<IReadOnlyList<string>> MoveAsync(JobRequest request, Torrent torrent, ItemMove move, CancellationToken cancellationToken)
    {
        var destination = move.Of(request.Destination);
        var now = (await OfAsync(request, torrent, cancellationToken).ConfigureAwait(false)).Select(move.Of).ToList();
        var elsewhere = Usual(destination, torrent).Select((path, place) => (path, place)).Where(file => now[file.place] != file.path).ToDictionary(file => file.place, file => now[file.place]);
        await host.State.SetAsync(request.JobId, Key, elsewhere.Count > 0 ? JsonSerializer.Serialize(elsewhere) : null, cancellationToken).ConfigureAwait(false);
        return [.. now.Select(path => FullPath(destination, path))];
    }

    private async Task<Dictionary<int, string>> MovedAsync(string jobId, CancellationToken cancellationToken) =>
        await host.State.GetAsync(jobId, Key, cancellationToken).ConfigureAwait(false) is { } kept ? JsonSerializer.Deserialize<Dictionary<int, string>>(kept) ?? [] : [];

    private static IEnumerable<string> Usual(Uri destination, Torrent torrent)
    {
        var folder = Uri.UnescapeDataString(destination.AbsolutePath).Trim('/');
        var inside = torrent.Files.Count > 1 ? RelativePath.Combine(folder, torrent.Name) : folder;
        return torrent.Files.Select(file => RelativePath.Combine(inside, file.Path.ToString().Replace('\\', '/')));
    }

    private string FullPath(Uri destination, string path) =>
        Path.Combine(BitTorrentEngine.LocalPathOf(host, new Uri(destination, "/")) ?? throw new InvalidOperationException($"{destination} isn't in a folder location"), path.Replace('/', Path.DirectorySeparatorChar));
}
