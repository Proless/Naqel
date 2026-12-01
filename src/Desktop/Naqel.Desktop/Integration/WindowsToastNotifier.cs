#if WINDOWS
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security;
using Microsoft.Win32;
using Windows.Data.Xml.Dom;
using Windows.UI.Notifications;

namespace Naqel.Desktop.Integration;

/// <summary>
/// Windows' toast notifications for an app that isn't packaged: Naqel registers its app id for the user, with its
/// name and icon, and shows its toasts under it.
/// </summary>
[SupportedOSPlatform("windows10.0.17763.0")]
internal sealed partial class WindowsToastNotifier : ISystemNotifier
{
    public const string AppId = "Naqel.Desktop";

    private readonly ToastNotifier _notifier;

    private WindowsToastNotifier(ToastNotifier notifier)
    {
        _notifier = notifier;
    }

    public static WindowsToastNotifier? Create(string iconPath)
    {
        try
        {
            using (var key = Registry.CurrentUser.CreateSubKey($@"Software\Classes\AppUserModelId\{AppId}"))
            {
                key.SetValue("DisplayName", "Naqel");
                key.SetValue("IconUri", iconPath);
            }
            // The taskbar groups the window under the same id, and toasts show as Naqel's
            _ = SetCurrentProcessExplicitAppUserModelID(AppId);
            return new WindowsToastNotifier(ToastNotificationManager.CreateToastNotifier(AppId));
        }
        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or SecurityException)
        {
            return null;
        }
    }

    public bool TryShow(string title, string message)
    {
        try
        {
            var xml = new XmlDocument();
            xml.LoadXml(ToastXml(title, message));
            _notifier.Show(new ToastNotification(xml));
            return true;
        }
        catch (Exception ex) when (ex is COMException or ArgumentException)
        {
            return false;
        }
    }

    internal static string ToastXml(string title, string message) =>
        $"<toast><visual><binding template=\"ToastGeneric\"><text>{SecurityElement.Escape(title)}</text><text>{SecurityElement.Escape(message)}</text></binding></visual></toast>";

    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int SetCurrentProcessExplicitAppUserModelID(string appId);
}
#endif
