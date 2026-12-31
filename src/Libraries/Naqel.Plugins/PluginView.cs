using System.Text.Json.Serialization;

namespace Naqel.Plugins;

/// <summary>
/// Something a plugin shows, as data: a title, a picture and facts at its head, and blocks below them that say what
/// they are, never how they look, so every UI draws them in its own way, on a wide screen or a phone. What's chosen in
/// it is kept by key, and handed back to the plugin when it's asked again, as <see cref="RefreshOn"/> says, or used,
/// as the settings of a transfer added with it. An engine shows one for a link before a transfer is added for it
/// (<see cref="ITransferEngine.InspectAsync"/>), and one for a transfer while it runs (<see cref="IEngineTransfer.GetViewAsync"/>);
/// a plugin's page is one (<see cref="PluginPage"/>).
/// </summary>
public sealed record PluginView
{
    /// <summary>What it's about, such as a video's title, or <c>null</c> where it doesn't say.</summary>
    public string? Title { get; init; }

    /// <summary>A small picture of it, such as a video's thumbnail; empty for none.</summary>
    public ReadOnlyMemory<byte> Image { get; init; }

    /// <summary>The picture's media type, such as <c>image/jpeg</c>.</summary>
    public string? ImageType { get; init; }

    /// <summary>What there is to say about it at a glance, such as how long a video is; translated as every fact is.</summary>
    public IReadOnlyList<Fact> Facts { get; init; } = [];

    /// <summary>What it holds, in order.</summary>
    public IReadOnlyList<ViewBlock> Blocks { get; init; } = [];

    /// <summary>
    /// The keys of what's chosen in it that change what it shows, such as a choice to take a video's whole playlist:
    /// the UIs ask the plugin again, with everything chosen, when one of them changes.
    /// </summary>
    public IReadOnlyList<string> RefreshOn { get; init; } = [];
}

/// <summary>
/// A part of a <see cref="PluginView"/>, by what it is: a text, a notice, facts, fields, items to choose from, a table,
/// a group of blocks, or buttons. A UI that doesn't know a kind of block leaves it out.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(TextBlock), "text")]
[JsonDerivedType(typeof(NoticeBlock), "notice")]
[JsonDerivedType(typeof(FactsBlock), "facts")]
[JsonDerivedType(typeof(FieldsBlock), "fields")]
[JsonDerivedType(typeof(ItemsBlock), "items")]
[JsonDerivedType(typeof(TableBlock), "table")]
[JsonDerivedType(typeof(GroupBlock), "group")]
[JsonDerivedType(typeof(ActionsBlock), "actions")]
public abstract record ViewBlock
{
    // The UIs know the kinds there are, so there are no others
    private protected ViewBlock()
    {
    }
}

/// <summary>
/// A text, in English; a plugin's catalog words it as <see cref="Key"/>, with <see cref="Arguments"/>.
/// </summary>
/// <param name="Text">What it says</param>
public sealed record TextBlock(string Text) : ViewBlock
{
    /// <summary>The key of its message in the plugin's catalog, or <c>null</c> to show it as it is.</summary>
    public string? Key { get; init; }

    /// <summary>The message's arguments by name.</summary>
    public IReadOnlyDictionary<string, string> Arguments { get; init; } = new Dictionary<string, string>();
}

/// <summary>
/// Something to know before going on, such as that a torrent's files can't be listed yet, of a tone that says how much
/// it matters; worded as a <see cref="TextBlock"/> is.
/// </summary>
/// <param name="Tone">How much it matters</param>
/// <param name="Title">What it says, in English</param>
public sealed record NoticeBlock(NoticeTone Tone, string Title) : ViewBlock
{
    /// <summary>More about it, or <c>null</c>.</summary>
    public string? Text { get; init; }

    /// <summary>The key of its messages in the plugin's catalog, its title's being <c>&lt;key&gt;.title</c> and its text's <c>&lt;key&gt;.text</c>, or <c>null</c>.</summary>
    public string? Key { get; init; }

    /// <summary>The messages' arguments by name.</summary>
    public IReadOnlyDictionary<string, string> Arguments { get; init; } = new Dictionary<string, string>();
}

/// <summary>How much a <see cref="NoticeBlock"/> matters.</summary>
public enum NoticeTone
{
    /// <summary>Good to know.</summary>
    Info,

    /// <summary>Something may not go as hoped.</summary>
    Warning,

    /// <summary>Something can't be done.</summary>
    Danger
}

/// <summary>Facts, more than the view's head shows, such as everything known about a torrent.</summary>
/// <param name="Facts">The facts, in order</param>
public sealed record FactsBlock(IReadOnlyList<Fact> Facts) : ViewBlock;

/// <summary>
/// Fields to fill in, drawn and checked as settings are: for a link's transfer, each has the key of one of the engine's
/// <see cref="ITransferEngine.TransferSettings"/>, with the choices and the default that fit the link.
/// </summary>
/// <param name="Fields">The fields, in order; one that doesn't apply is left out</param>
public sealed record FieldsBlock(IReadOnlyList<SettingDefinition> Fields) : ViewBlock;

/// <summary>
/// Items to choose from, such as a torrent's files or a playlist's videos, as a list, or as a tree where items hold
/// others, as folders do. What's chosen is the ids of the items chosen that hold none, separated by commas, kept as
/// <see cref="Key"/>; for a link's transfer, that's one of the engine's <see cref="ITransferEngine.TransferSettings"/>, a
/// <see cref="SettingKind.Choice"/> that's <see cref="SettingDefinition.Multiple"/> with no choices of its own.
/// </summary>
/// <param name="Key">The key of what's chosen</param>
/// <param name="Title">What the items are, in English, such as <c>Files</c>; worded as the setting <see cref="Key"/> is, <c>transferSettings.&lt;key&gt;.title</c> for a transfer's</param>
/// <param name="Items">The items, in order</param>
/// <remarks>
/// Where every item has a link of its own (<see cref="ViewItem.Link"/>), the user can have a transfer for each item chosen instead
/// of one for all of them, a link standing for several things then: each transfer is for the item's link, with the same resolver
/// and what's chosen in the view but for <see cref="Key"/> and <see cref="ListSettings"/>, and goes into the item's
/// <see cref="ViewItem.Folder"/>, so what's saved is in the same place either way.
/// </remarks>
public sealed record ItemsBlock(string Key, string Title, IReadOnlyList<ViewItem> Items) : ViewBlock
{
    /// <summary>
    /// The keys of the view's fields that are about the items together, such as how many of a playlist's videos to download,
    /// which a transfer for one item alone doesn't get.
    /// </summary>
    public IReadOnlyList<string> ListSettings { get; init; } = [];

    /// <summary>Whether there are more items than those listed, which only one transfer for all of them gets.</summary>
    public bool HasMore { get; init; }
}

/// <summary>
/// One of an <see cref="ItemsBlock"/>'s items: a name, such as a file's, facts, such as its size, which the UIs add up
/// for what's chosen where they're sizes, and the items it holds.
/// </summary>
/// <param name="Id">What it's chosen as, unique in its block, with no comma</param>
/// <param name="Title">Its name, as it is, such as a file's</param>
public sealed record ViewItem(string Id, string Title)
{
    /// <summary>What there is to say about it, such as its size or how long it is.</summary>
    public IReadOnlyList<Fact> Facts { get; init; } = [];

    /// <summary>The items it holds, as a folder its files; it's chosen when they all are.</summary>
    public IReadOnlyList<ViewItem> Children { get; init; } = [];

    /// <summary>Whether it's chosen to begin with, for one that holds none.</summary>
    public bool Chosen { get; init; } = true;

    /// <summary>
    /// A link to it alone, such as a playlist's video's, which the resolver that shows it takes, or <c>null</c> where it has
    /// none, as a torrent's files don't.
    /// </summary>
    public Uri? Link { get; init; }

    /// <summary>
    /// Where a transfer for all the items puts it, as a <see cref="RelativePath"/>, such as a folder of the playlist's name; empty
    /// for the destination itself.
    /// </summary>
    public string Folder { get; init; } = "";
}

/// <summary>
/// Rows of the same facts, such as a torrent's peers, each a row with a cell for each column, which a UI shows as a
/// table where there's room, or else a row below another, each with its columns' titles. Worded as
/// <c>tables.&lt;key&gt;.title</c> and <c>.empty</c>, a column's title as <c>tables.&lt;key&gt;.columns.&lt;column&gt;.title</c>
/// and a text in it as <c>.values.&lt;text&gt;</c>, as a fact's is.
/// </summary>
/// <param name="Key">What it is, to word it by</param>
/// <param name="Title">What its rows are, in English, such as <c>Peers</c></param>
/// <param name="Columns">Its columns, in order</param>
/// <param name="Rows">Its rows, in order</param>
public sealed record TableBlock(string Key, string Title, IReadOnlyList<TableColumn> Columns, IReadOnlyList<TableRow> Rows) : ViewBlock
{
    /// <summary>What to say while there are no rows, in English, such as that no peer is connected yet, or <c>null</c>.</summary>
    public string? Empty { get; init; }

    /// <summary>
    /// Buttons on each row, such as a found video's <c>Download</c>, each pressed with the row's id among the request's
    /// <see cref="PageRequest.Rows"/>; only a page's, as an <see cref="ActionsBlock"/>'s are.
    /// </summary>
    public IReadOnlyList<ViewAction> Actions { get; init; } = [];

    /// <summary>
    /// Whether several rows can be selected, for one of the <see cref="Actions"/> to be pressed for all of them at once.
    /// </summary>
    public bool Selectable { get; init; }
}

/// <summary>A column of a <see cref="TableBlock"/>: what's in it, and of what kind, which says how a UI shows it.</summary>
/// <param name="Key">What it is, unique in its table</param>
/// <param name="Title">Its title, in English</param>
/// <param name="Kind">What its cells are, as a fact's kind</param>
public sealed record TableColumn(string Key, string Title, FactKind Kind);

/// <summary>A row of a <see cref="TableBlock"/>.</summary>
/// <param name="Id">What it's about, unique in its table, such as a peer's address</param>
/// <param name="Cells">A cell for each column, in the columns' order</param>
public sealed record TableRow(string Id, IReadOnlyList<TableCell> Cells)
{
    /// <summary>A small picture at its start, such as a video's thumbnail, as bytes, or empty for none.</summary>
    public ReadOnlyMemory<byte> Image { get; init; }

    /// <summary>The picture's media type, such as <c>image/jpeg</c>, or <c>null</c> for none.</summary>
    public string? ImageType { get; init; }

    /// <summary>
    /// What the table's buttons that copy (<see cref="ViewAction.Copies"/>) copy of this row, such as its link, by their
    /// keys; a UI leaves out a button the row has no text for.
    /// </summary>
    public IReadOnlyDictionary<string, string> CopyTexts { get; init; } = new Dictionary<string, string>();
}

/// <summary>A cell of a <see cref="TableRow"/>: a number, or for a column of <see cref="FactKind.Text"/> a text; empty for neither.</summary>
public sealed record TableCell
{
    /// <summary>Its number, for every kind of column but <see cref="FactKind.Text"/>.</summary>
    public double? Number { get; init; }

    /// <summary>Its text, for a column of <see cref="FactKind.Text"/>.</summary>
    public string? Text { get; init; }

    /// <summary>A cell of a number.</summary>
    public static TableCell NumberOf(double number) => new() { Number = number };

    /// <summary>A cell of a text.</summary>
    public static TableCell TextOf(string? text) => new() { Text = text };
}

/// <summary>
/// Blocks with a title of their own, such as a torrent's peers, which a UI may show on a tab of their own, or under
/// their title. Worded as <c>groups.&lt;key&gt;.title</c>.
/// </summary>
/// <param name="Key">What it is, unique in its view, to word it by</param>
/// <param name="Title">Its title, in English</param>
/// <param name="Blocks">What it holds, in order; a group in a group is drawn as a block of it</param>
public sealed record GroupBlock(string Key, string Title, IReadOnlyList<ViewBlock> Blocks) : ViewBlock;

/// <summary>
/// Buttons, such as a search's: pressing one asks the page again with what's typed in its fields
/// (<see cref="PageRequest.Action"/>), or responds to a prompt (<see cref="PromptResponse.Action"/>). Only a page's and a
/// prompt's: a UI leaves them out of a link's view and a transfer's, where nothing would take the response.
/// </summary>
/// <param name="Actions">The buttons, in order; the first <see cref="ActionKind.Primary"/> one is also what pressing
/// Enter in a field does</param>
public sealed record ActionsBlock(IReadOnlyList<ViewAction> Actions) : ViewBlock;

/// <summary>
/// A button of a view, worded as its page's <c>pages.&lt;page&gt;.actions.&lt;key&gt;.title</c>, or its prompt's
/// <c>&lt;key&gt;.actions.&lt;key&gt;.title</c>.
/// </summary>
/// <param name="Key">What it does, unique in its page or prompt, such as <c>search</c></param>
/// <param name="Title">What it says, in English, such as <c>Search</c></param>
public sealed record ViewAction(string Key, string Title)
{
    /// <summary>How much it stands out, and whether what it does can't be undone.</summary>
    public ActionKind Kind { get; init; }

    /// <summary>
    /// A web page (http or https) the button opens in the browser instead, such as a service's sign-in page or a found
    /// video's own: it neither asks the page again nor responds to the prompt.
    /// </summary>
    public Uri? Url { get; init; }

    /// <summary>
    /// Whether a button of a page's table's rows copies their texts for it (<see cref="TableRow.CopyTexts"/>) to the clipboard
    /// instead, those of several rows a line each: a UI does so by itself, without asking the page.
    /// </summary>
    public bool Copies { get; init; }

    /// <summary>
    /// What to know before a page's button does it, such as what's deleted, in English, or <c>null</c>: a UI then asks first,
    /// naming the rows it's for. Worded as its title is, <c>pages.&lt;page&gt;.actions.&lt;key&gt;.confirm</c>.
    /// </summary>
    public string? Confirm { get; init; }
}

/// <summary>
/// How a <see cref="ViewAction"/> stands out.
/// </summary>
public enum ActionKind
{
    /// <summary>As most buttons do.</summary>
    Secondary,

    /// <summary>The main thing to do, such as searching: one of a block.</summary>
    Primary,

    /// <summary>What can't be undone, such as removing something.</summary>
    Danger
}
