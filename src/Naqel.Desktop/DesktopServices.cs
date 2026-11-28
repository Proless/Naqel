using Avalonia.Controls;
using Avalonia.Controls.Notifications;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Naqel.Desktop.Integration;
using Naqel.Presentation;

namespace Naqel.Desktop;

/// <summary>
/// The desktop the view models run on, through Avalonia: its UI thread, folder picker and launcher. A notification
/// shows in the window while the user looks at it, and through the system otherwise.
/// </summary>
internal sealed class DesktopServices(Window window, ISystemNotifier? notifier = null, Func<bool>? looking = null) : IDesktopServices
{
    // Whether the user looks at the window: it's shown, in front, and not minimized. The tests say so themselves,
    // since a headless window is never in front
    private readonly Func<bool> _looking = looking ?? (() => window.IsVisible && window.IsActive && window.WindowState != WindowState.Minimized);

    private readonly WindowNotificationManager _notifications = new(window) { Position = NotificationPosition.BottomRight, MaxItems = 3 };

    public void Post(Action action) => Dispatcher.UIThread.Post(action);

    public async Task<string?> PickFolderAsync(string title)
    {
        var folders = await window.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = title, AllowMultiple = false }).ConfigureAwait(true);
        return folders.Count > 0 ? folders[0].TryGetLocalPath() : null;
    }

    public async Task OpenUrlAsync(Uri url) => await window.Launcher.LaunchUriAsync(url).ConfigureAwait(true);

    public void Notify(string title, string message) => Dispatcher.UIThread.Post(() =>
    {
        if (_looking() || notifier?.TryShow(title, message) != true)
        {
            _notifications.Show(new Notification(title, message, NotificationType.Information, TimeSpan.FromSeconds(5)));
        }
    });
}
