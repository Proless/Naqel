namespace Naqel.Presentation;

/// <summary>
/// What the view models need from the desktop they run on: the UI thread, pickers, the browser and notifications.
/// The desktop app implements it with its UI framework; tests with fakes.
/// </summary>
public interface IDesktopServices
{
    /// <summary>
    /// Runs <paramref name="action"/> on the UI thread, where the view models change.
    /// </summary>
    void Post(Action action);

    /// <summary>
    /// Lets the user pick a folder of this computer.
    /// </summary>
    /// <returns>The folder's full path, or <c>null</c> when the user didn't pick one</returns>
    Task<string?> PickFolderAsync(string title);

    /// <summary>
    /// Opens a page in the user's browser, such as a service's sign-in page.
    /// </summary>
    Task OpenUrlAsync(Uri url);

    /// <summary>
    /// Tells the user something happened, such as a job that completed, also while the window is hidden.
    /// </summary>
    void Notify(string title, string message);
}
