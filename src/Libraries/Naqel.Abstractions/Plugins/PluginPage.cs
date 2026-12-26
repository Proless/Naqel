namespace Naqel.Plugins;

/// <summary>
/// A page of a plugin's own, which the UIs list with their sections, such as a search: it shows a
/// <see cref="PluginView"/> of the plugin's, and its fields and buttons go back to the plugin, which responds with the
/// view as it is then, or with links for the user to add. Its title and description are English: the plugin's catalogs
/// word them as <c>pages.&lt;key&gt;.title</c> and <c>.description</c>, and its view's fields and buttons as
/// <c>pages.&lt;key&gt;.fields.&lt;field&gt;.…</c> and <c>pages.&lt;key&gt;.actions.&lt;action&gt;.title</c>.
/// </summary>
/// <param name="Key">The page's stable key, unique in its plugin, such as <c>search</c></param>
/// <param name="Title">What it's called, as its section is, such as <c>Search videos</c></param>
/// <param name="Icon">The icon beside its title</param>
public sealed record PluginPage(string Key, string Title, PageIcon Icon)
{
    /// <summary>What it's for, shown under its title, or <c>null</c>.</summary>
    public string? Description { get; init; }

    /// <summary>
    /// Whether what it shows changes by itself, such as a feed's new items: while it's open and in sight, a UI asks for
    /// it again every few seconds, with what's typed in it.
    /// </summary>
    public bool Live { get; init; }

    /// <summary>
    /// The service whose accounts it's about (<see cref="IAccountProvider.Service"/>), such as one's files there, or
    /// <c>null</c>: the UIs list it only while the user is signed in to one.
    /// </summary>
    public string? Service { get; init; }
}

/// <summary>
/// The icon beside a <see cref="PluginPage"/>'s title, one of those every UI has.
/// </summary>
public enum PageIcon
{
    /// <summary>A page.</summary>
    Page,

    /// <summary>Searching.</summary>
    Search,

    /// <summary>Videos.</summary>
    Video,

    /// <summary>Music and sound.</summary>
    Music,

    /// <summary>Feeds and subscriptions.</summary>
    Feed,

    /// <summary>A list.</summary>
    List,

    /// <summary>Downloads.</summary>
    Download,

    /// <summary>Favourites.</summary>
    Star,

    /// <summary>Sites and the web.</summary>
    Globe,

    /// <summary>Dates and schedules.</summary>
    Calendar
}

/// <summary>
/// What a <see cref="PluginPage"/> is asked: to show itself, or to do what one of its view's buttons says.
/// </summary>
public sealed record PageRequest
{
    /// <summary>
    /// What's typed in the view's fields, by key; empty when it's first shown, as the plugin's view starts from its
    /// fields' defaults.
    /// </summary>
    public IReadOnlyDictionary<string, string> Values { get; init; } = new Dictionary<string, string>();

    /// <summary>
    /// The key of the button pressed (<see cref="ViewAction.Key"/>), or <c>null</c> to show the page as it is now.
    /// </summary>
    public string? Action { get; init; }

    /// <summary>
    /// For a button of a table's rows (<see cref="TableBlock.Actions"/>), the ids of those it was pressed for
    /// (<see cref="TableRow.Id"/>): the row it's on, or each one selected (<see cref="TableBlock.Selectable"/>); empty
    /// for any other button.
    /// </summary>
    public IReadOnlyList<string> Rows { get; init; } = [];
}

/// <summary>
/// What a <see cref="PluginPage"/> responds with.
/// </summary>
public sealed record PageResponse
{
    /// <summary>
    /// The page's view as it is now, or <c>null</c> to keep what's shown, as after a button that only hands over links;
    /// a page that's shown for the first time responds with one.
    /// </summary>
    public PluginView? View { get; init; }

    /// <summary>
    /// Links for the user to add, such as a video found: a UI starts a new transfer with them, where the user chooses where they
    /// go, rather than adding them itself.
    /// </summary>
    public IReadOnlyList<Uri> Links { get; init; } = [];

    /// <summary>
    /// The resolver the <see cref="Links"/> are for (<see cref="TransferResolver.Name"/>), such as the plugin's own for what's
    /// in the user's account, which each starts with in a UI, or <c>null</c> for the first that takes it, in the user's order.
    /// </summary>
    public string? Resolver { get; init; }

    /// <summary>What happened, in Naqel's language, such as <c>Saved</c>, or <c>null</c> for nothing to say.</summary>
    public string? Message { get; init; }
}
