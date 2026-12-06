using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace Naqel.Desktop;

/// <summary>
/// What the app does through its window: the system's folder and file pickers, and opening a link in the user's browser.
/// </summary>
internal sealed class WindowServices(Window window)
{
    /// <summary>Lets the user pick a folder of this computer; its full path, or <c>null</c> when none was picked.</summary>
    public async Task<string?> PickFolderAsync(string title)
    {
        var folders = await window.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = title, AllowMultiple = false }).ConfigureAwait(true);
        return folders.Count > 0 ? folders[0].TryGetLocalPath() : null;
    }

    /// <summary>Lets the user pick files of this computer; their full paths, none when none were picked.</summary>
    public async Task<IReadOnlyList<string>> PickFilesAsync(string title)
    {
        var files = await window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = title, AllowMultiple = true }).ConfigureAwait(true);
        return [.. files.Select(file => file.TryGetLocalPath()).OfType<string>()];
    }

    /// <summary>Opens a link in the user's browser, such as a service's sign-in page.</summary>
    public async Task OpenUrlAsync(Uri url) => await window.Launcher.LaunchUriAsync(url).ConfigureAwait(true);
}
