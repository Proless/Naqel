namespace Naqel.Desktop.Host;

/// <summary>
/// Makes a page in the window behave as an app's, not as one in a browser, whichever Naqel it's from: no browser menu on a right
/// click, no browser shortcuts such as reload, print, search and zoom, no hand as the pointer, and no text selected or dragged outside fields. In fields,
/// selecting, copying and pasting work, with the system's menu. The page's own menus and shortcuts go on working, as only what the
/// browser would do is prevented.
/// </summary>
internal static class AppPage
{
    /// <summary>Run in each page once it has loaded. The style is set through the CSSOM, which the page's security policy allows.</summary>
    public const string Script = """
        (() => {
          if (window.naqelAppPage) return;
          window.naqelAppPage = true;
          const field = (target) => target instanceof Element && target.closest('input, textarea, [contenteditable]:not([contenteditable="false"])');
          const style = new CSSStyleSheet();
          style.replaceSync(`
            :root { -webkit-user-select: none; user-select: none; overscroll-behavior: none; }
            * { cursor: default !important; }
            input, textarea, [contenteditable]:not([contenteditable="false"]) { -webkit-user-select: text; user-select: text; }
            input:not([type="checkbox"], [type="radio"], [type="button"], [type="range"]), textarea, [contenteditable]:not([contenteditable="false"]) { cursor: text !important; }
            a, img { -webkit-user-drag: none; }`);
          document.adoptedStyleSheets = [...document.adoptedStyleSheets, style];
          addEventListener('contextmenu', (e) => { if (!field(e.target)) e.preventDefault(); });
          addEventListener('keydown', (e) => {
            const key = (e.key ?? '').toLowerCase();
            const control = (e.ctrlKey || e.metaKey) && !e.altKey;
            if (['f3', 'f5', 'f7', 'f12'].includes(key) || (control && (['f', 'g', 'h', 'j', 'o', 'p', 'r', 's', 'u', '+', '-', '=', '0'].includes(key) || (e.shiftKey && ['i', 'c', 'delete'].includes(key))))) e.preventDefault();
          }, true);
          addEventListener('wheel', (e) => { if (e.ctrlKey) e.preventDefault(); }, { passive: false });
          // A middle click would open another window
          addEventListener('auxclick', (e) => { if (e.button === 1) e.preventDefault(); });
        })();
        """;
}
