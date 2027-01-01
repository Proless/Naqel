using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Avalonia.Platform;

namespace Naqel.Desktop.Integration;

/// <summary>
/// WebView2's settings Avalonia's web view has none of its own for, which make it a part of the app rather than a browser: no
/// address of what's pointed at in the corner, no browser menu and shortcuts, no zoom, no autofill and no swiping back. WebKitGTK has none of
/// these but the menu and some shortcuts, which <see cref="Host.AppPage"/> takes.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class WebView2Settings
{
    /// <summary>Applies them to a web view just made, from its next page on.</summary>
    public static void Apply(IWindowsWebView2PlatformHandle webView)
    {
        var view = (ICoreWebView2)Marshal.GetObjectForIUnknown(webView.CoreWebView2);
        var settings = view.GetSettings();
        // An older WebView2 may not have all of them
        if (settings is ICoreWebView2Settings6 all)
        {
            all.PutIsStatusBarEnabled(false);
            all.PutIsZoomControlEnabled(false);
            all.PutIsBuiltInErrorPageEnabled(false);
            all.PutAreBrowserAcceleratorKeysEnabled(false);
            all.PutIsPasswordAutosaveEnabled(false);
            all.PutIsGeneralAutofillEnabled(false);
            all.PutIsPinchZoomEnabled(false);
            all.PutIsSwipeNavigationEnabled(false);
        }
    }

    // As far as they're used, in the order of WebView2.idl, which is what counts
    [ComImport, Guid("76ECEACB-0462-4D94-AC83-423A6793775E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ICoreWebView2
    {
        [return: MarshalAs(UnmanagedType.IUnknown)]
        object GetSettings();
    }

    [ComImport, Guid("11CB3ACD-9BC8-43B8-83BF-F40753714F87"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ICoreWebView2Settings6
    {
        [return: MarshalAs(UnmanagedType.Bool)] bool GetIsScriptEnabled();
        void PutIsScriptEnabled([MarshalAs(UnmanagedType.Bool)] bool on);
        [return: MarshalAs(UnmanagedType.Bool)] bool GetIsWebMessageEnabled();
        void PutIsWebMessageEnabled([MarshalAs(UnmanagedType.Bool)] bool on);
        [return: MarshalAs(UnmanagedType.Bool)] bool GetAreDefaultScriptDialogsEnabled();
        void PutAreDefaultScriptDialogsEnabled([MarshalAs(UnmanagedType.Bool)] bool on);
        [return: MarshalAs(UnmanagedType.Bool)] bool GetIsStatusBarEnabled();
        void PutIsStatusBarEnabled([MarshalAs(UnmanagedType.Bool)] bool on);
        [return: MarshalAs(UnmanagedType.Bool)] bool GetAreDevToolsEnabled();
        void PutAreDevToolsEnabled([MarshalAs(UnmanagedType.Bool)] bool on);
        [return: MarshalAs(UnmanagedType.Bool)] bool GetAreDefaultContextMenusEnabled();
        void PutAreDefaultContextMenusEnabled([MarshalAs(UnmanagedType.Bool)] bool on);
        [return: MarshalAs(UnmanagedType.Bool)] bool GetAreHostObjectsAllowed();
        void PutAreHostObjectsAllowed([MarshalAs(UnmanagedType.Bool)] bool on);
        [return: MarshalAs(UnmanagedType.Bool)] bool GetIsZoomControlEnabled();
        void PutIsZoomControlEnabled([MarshalAs(UnmanagedType.Bool)] bool on);
        [return: MarshalAs(UnmanagedType.Bool)] bool GetIsBuiltInErrorPageEnabled();
        void PutIsBuiltInErrorPageEnabled([MarshalAs(UnmanagedType.Bool)] bool on);
        [return: MarshalAs(UnmanagedType.LPWStr)] string GetUserAgent();
        void PutUserAgent([MarshalAs(UnmanagedType.LPWStr)] string userAgent);
        [return: MarshalAs(UnmanagedType.Bool)] bool GetAreBrowserAcceleratorKeysEnabled();
        void PutAreBrowserAcceleratorKeysEnabled([MarshalAs(UnmanagedType.Bool)] bool on);
        [return: MarshalAs(UnmanagedType.Bool)] bool GetIsPasswordAutosaveEnabled();
        void PutIsPasswordAutosaveEnabled([MarshalAs(UnmanagedType.Bool)] bool on);
        [return: MarshalAs(UnmanagedType.Bool)] bool GetIsGeneralAutofillEnabled();
        void PutIsGeneralAutofillEnabled([MarshalAs(UnmanagedType.Bool)] bool on);
        [return: MarshalAs(UnmanagedType.Bool)] bool GetIsPinchZoomEnabled();
        void PutIsPinchZoomEnabled([MarshalAs(UnmanagedType.Bool)] bool on);
        [return: MarshalAs(UnmanagedType.Bool)] bool GetIsSwipeNavigationEnabled();
        void PutIsSwipeNavigationEnabled([MarshalAs(UnmanagedType.Bool)] bool on);
    }
}
