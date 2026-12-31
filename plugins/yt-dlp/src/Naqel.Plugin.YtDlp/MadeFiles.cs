using System.Text.Json;
using Naqel.Plugins;

namespace Naqel.Plugin.YtDlp;

/// <summary>
/// What yt-dlp made in a transfer's folder that isn't all saved yet, kept with the transfer: after a pause, a restart, or where it
/// couldn't be saved, it's saved from there, and yt-dlp isn't asked for it again, nor for anything once it had it all.
/// </summary>
internal sealed class MadeFiles : IDisposable
{
    /// <summary>The engine state's key for it, as JSON.</summary>
    public const string Key = "made";

    private readonly IEngineState _state;
    private readonly string _transferId;
    private readonly string _folder;
    // Held while it's kept, as what's made and what's saved change it at once
    private readonly SemaphoreSlim _keeping = new(1, 1);
    private volatile Kept _kept;

    private MadeFiles(IEngineState state, string transferId, string folder, Kept kept)
    {
        _state = state;
        _transferId = transferId;
        _folder = folder;
        _kept = kept;
    }

    /// <summary>What there is, in the order it was made.</summary>
    public IReadOnlyList<MadeFile> Files => _kept.Files;

    /// <summary>Whether yt-dlp made all the transfer asked for, saved since or not.</summary>
    public bool IsAll => _kept.IsAll;

    /// <summary>
    /// What a transfer kept, but for what isn't in its folder anymore though it isn't saved: yt-dlp has to make that anew.
    /// </summary>
    public static async Task<MadeFiles> LoadAsync(IEngineState state, string transferId, string folder, Func<MadeFile, MadePart, bool> isSaved, CancellationToken cancellationToken)
    {
        var kept = await state.GetAsync(transferId, Key, cancellationToken).ConfigureAwait(false) is { } text && JsonSerializer.Deserialize<Kept>(text) is { } read ? read : new Kept(IsAll: false, []);
        List<MadeFile> there = [.. kept.Files.Where(file => file.Parts.All(part => isSaved(file, part) || File.Exists(Path.Combine(folder, part.Path))))];
        return new MadeFiles(state, transferId, folder, new Kept(kept.IsAll && there.Count == kept.Files.Count, there));
    }

    /// <summary>
    /// Keeps a file yt-dlp ended with, instead of an earlier one of the same path, and deletes what isn't saved of it, such as
    /// subtitles it has in it now, or all of a video that's saved by its chapters.
    /// </summary>
    public async Task AddAsync(MadeFile file, CancellationToken cancellationToken)
    {
        await ChangeAsync(kept => kept with { Files = [.. kept.Files.Where(other => other.Path != file.Path), file] }, cancellationToken).ConfigureAwait(false);
        DeleteBut([.. file.Parts.Select(part => part.Path)], file.Path);
    }

    /// <summary>Keeps that yt-dlp made all the transfer asked for.</summary>
    public Task HasAllAsync(CancellationToken cancellationToken) => ChangeAsync(kept => kept with { IsAll = true }, cancellationToken);

    /// <summary>Forgets a file once it's saved, and deletes what's left of it.</summary>
    public async Task ForgetAsync(MadeFile file, CancellationToken cancellationToken)
    {
        await ChangeAsync(kept => kept with { Files = [.. kept.Files.Where(other => other.Path != file.Path)] }, cancellationToken).ConfigureAwait(false);
        DeleteBut([], file.Path);
    }

    // Deletes what yt-dlp left of a video, but for some of it
    private void DeleteBut(IReadOnlyCollection<string> kept, string path)
    {
        var folder = Path.GetDirectoryName(Path.Combine(_folder, path))!;
        var name = Path.GetFileNameWithoutExtension(path);
        var stays = kept.Select(each => Path.GetFullPath(Path.Combine(_folder, each))).ToHashSet(StringComparer.Ordinal);
        try
        {
            if (Directory.Exists(folder))
            {
                foreach (var left in Directory.GetFiles(folder).Where(left => Path.GetFileName(left).StartsWith(name + ".", StringComparison.Ordinal) && !stays.Contains(Path.GetFullPath(left))))
                {
                    File.Delete(left);
                }
            }
            var chapters = Path.Combine(folder, name);
            if (Directory.Exists(chapters) && !Directory.GetFiles(chapters).Any(left => stays.Contains(Path.GetFullPath(left))))
            {
                Directory.Delete(chapters, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Naqel deletes it with the transfer's folder
        }
    }

    public void Dispose() => _keeping.Dispose();

    private async Task ChangeAsync(Func<Kept, Kept> change, CancellationToken cancellationToken)
    {
        await _keeping.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var changed = change(_kept);
            await _state.SetAsync(_transferId, Key, JsonSerializer.Serialize(changed), cancellationToken).ConfigureAwait(false);
            _kept = changed;
        }
        finally
        {
            _keeping.Release();
        }
    }

    private sealed record Kept(bool IsAll, IReadOnlyList<MadeFile> Files);
}

/// <summary>A video yt-dlp made, with what's kept of it.</summary>
/// <param name="Path">Its file's path in the transfer's folder, with <c>/</c></param>
/// <param name="Length">How long that is, in bytes</param>
/// <param name="Id">The video's id (<see cref="YtDlpFile.Id"/>)</param>
/// <param name="Video">What yt-dlp says of it (<see cref="YtDlpFile.Video"/>)</param>
/// <param name="InPlaylist">Whether it's one of a playlist's</param>
/// <param name="Parts">What's saved of it, in that order</param>
internal sealed record MadeFile(string Path, long Length, string? Id, IReadOnlyDictionary<string, string> Video, bool InPlaylist, IReadOnlyList<MadePart> Parts)
{
    /// <summary>The video as the user sees it until it's saved, downloaded whole.</summary>
    public TransferFile Shown => new("", Video.GetValueOrDefault("title") ?? System.IO.Path.GetFileNameWithoutExtension(Path), Length, Length, Done: false);
}

/// <summary>One of a video's files.</summary>
/// <param name="Path">Its path in the transfer's folder, with <c>/</c></param>
/// <param name="Ending">What its name has after the video's</param>
/// <param name="Length">How long it is, in bytes</param>
internal sealed record MadePart(string Path, string Ending, long Length);
