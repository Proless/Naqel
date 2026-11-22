using Avalonia.Controls;
using Avalonia.Controls.Notifications;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Naqel.Presentation;

namespace Naqel.Desktop;

/// <summary>
/// The desktop the view models run on, through Avalonia: its UI thread, folder picker and launcher. Notifications
/// show in the window for now; the system's own come next.
/// </summary>
internal sealed class DesktopServices(Window window) : IDesktopServices
{
    private readonly WindowNotificationManager _notifications = new(window) { Position = NotificationPosition.BottomRight, MaxItems = 3 };

    public void Post(Action action) => Dispatcher.UIThread.Post(action);

    public async Task<string?> PickFolderAsync(string title)
    {
        var folders = await window.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = title, AllowMultiple = false }).ConfigureAwait(true);
        return folders.Count > 0 ? folders[0].TryGetLocalPath() : null;
    }

    public async Task OpenUrlAsync(Uri url) => await window.Launcher.LaunchUriAsync(url).ConfigureAwait(true);

    public void Notify(string title, string message) =>
        Dispatcher.UIThread.Post(() => _notifications.Show(new Notification(title, message, NotificationType.Information, TimeSpan.FromSeconds(5))));
}
