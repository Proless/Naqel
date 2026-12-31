using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Naqel.Plugins;

namespace Naqel.Plugin.RealDebrid;

/// <summary>
/// The plugin's page of the user's account at Real-Debrid: its torrents and its downloads, a list each, whoever added them,
/// with whether each was added to Naqel. Those that weren't can go to New transfer, such as what the user added on
/// Real-Debrid's site on another device, and any can be deleted there; nothing is added or deleted by itself.
/// </summary>
[SuppressMessage("Design", "CA1001", Justification = "The lock never creates a wait handle, so it holds nothing to release")]
internal sealed class AccountPage(RealDebridApi api, Torrents torrents, HandedOut handedOut, IAccounts accounts, ITransfers transfers, Texts texts, TimeProvider time)
{
    /// <summary>The page's key.</summary>
    public const string Key = "account";

    /// <summary>The filter by whether an entry was added to Naqel.</summary>
    public const string FilterField = "filter";

    /// <summary>Its choice of all of them, which the page starts with.</summary>
    public const string All = "all";

    /// <summary>Its choice of those no transfer through Real-Debrid is there for.</summary>
    public const string NotAdded = "notAdded";

    /// <summary>Its choice of those there's one for.</summary>
    public const string Added = "added";

    /// <summary>The field for a part of an entry's name.</summary>
    public const string NameField = "name";

    /// <summary>An entry's button that hands it to New transfer.</summary>
    public const string AddAction = "add";

    /// <summary>A torrent's button that copies its magnet link.</summary>
    public const string CopyMagnetAction = "copyMagnetLink";

    /// <summary>A download's button that copies where Real-Debrid has it to download.</summary>
    public const string CopyDownloadAction = "copyDownloadLink";

    /// <summary>An entry's button that deletes it at Real-Debrid.</summary>
    public const string DeleteAction = "delete";

    /// <summary>The key of the list of the torrents, and of its table.</summary>
    public const string TorrentsList = "torrents";

    /// <summary>The key of the list of the downloads that aren't a listed torrent's files, and of its table.</summary>
    public const string DownloadsList = "downloads";

    /// <summary>The most entries a list shows at once; the others are found by their names.</summary>
    public const int Most = 200;

    // How long what Real-Debrid said is shown before it's asked again, while the page is open, and after it couldn't be asked
    private static readonly TimeSpan Fresh = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);
    private const int DeletionsAtOnce = 8;

    /// <summary>The page, as the side bar names it.</summary>
    public static PluginPage Page { get; } = new(Key, "Real-Debrid", PageIcon.Download)
    {
        Description = "Manage the torrents and downloads in your Real-Debrid account.",
        Live = true,
        Service = RealDebridApi.Service
    };

    /// <summary>The page's words, by key, in English, beside its own title and description and the plugin's messages.</summary>
    public static IReadOnlyDictionary<string, string> Words { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [$"pages.{Key}.fields.{FilterField}.title"] = "Filter",
        [$"pages.{Key}.fields.{FilterField}.choices.{All}"] = "All",
        [$"pages.{Key}.fields.{FilterField}.choices.{NotAdded}"] = "Not added",
        [$"pages.{Key}.fields.{FilterField}.choices.{Added}"] = "Added",
        [$"pages.{Key}.fields.{NameField}.title"] = "Filter by name",
        [$"pages.{Key}.actions.{AddAction}.title"] = "Add to Naqel",
        [$"pages.{Key}.actions.{CopyMagnetAction}.title"] = "Copy magnet link",
        [$"pages.{Key}.actions.{CopyDownloadAction}.title"] = "Copy download link",
        [$"pages.{Key}.actions.{DeleteAction}.title"] = "Delete from Real-Debrid",
        [$"pages.{Key}.actions.{DeleteAction}.confirm"] = "The selected items will be permanently deleted from your Real-Debrid account. Downloaded files are kept. Transfers still waiting for Real-Debrid may fail.",
        ["facts.account.title"] = "Account",
        ["facts.premium.title"] = "Premium until",
        ["facts.type.title"] = "Account type",
        ["facts.type.values.Free"] = "Free",
        ["facts.active.title"] = "Active torrents",
        ["notices.unread.title"] = "Couldn't load the account {name}",
        [$"groups.{TorrentsList}.title"] = "Torrents",
        [$"groups.{DownloadsList}.title"] = "Downloads",
        [$"texts.{TorrentsList}.none"] = "No torrents",
        [$"texts.{TorrentsList}.noMatch"] = "No matching torrents",
        [$"texts.{DownloadsList}.none"] = "No downloads",
        [$"texts.{DownloadsList}.noMatch"] = "No matching downloads",
        ["texts.newest"] = "Showing the newest {shown} of {count}. Filter by name to find older items.",
        [$"tables.{TorrentsList}.title"] = "Torrents",
        [$"tables.{TorrentsList}.columns.name.title"] = "Name",
        [$"tables.{TorrentsList}.columns.size.title"] = "Size",
        [$"tables.{TorrentsList}.columns.added.title"] = "Date",
        [$"tables.{TorrentsList}.columns.state.title"] = "Status",
        [$"tables.{TorrentsList}.columns.state.values.Ready"] = "Ready",
        [$"tables.{TorrentsList}.columns.state.values.Downloading"] = "Downloading",
        [$"tables.{TorrentsList}.columns.state.values.Queued"] = "Queued",
        [$"tables.{TorrentsList}.columns.state.values.Processing"] = "Processing",
        [$"tables.{TorrentsList}.columns.state.values.Retrieving metadata"] = "Retrieving metadata",
        [$"tables.{TorrentsList}.columns.state.values.Awaiting file selection"] = "Awaiting file selection",
        [$"tables.{TorrentsList}.columns.state.values.Failed"] = "Failed",
        [$"tables.{TorrentsList}.columns.naqel.title"] = "Naqel",
        [$"tables.{TorrentsList}.columns.naqel.values.Added"] = "Added",
        [$"tables.{TorrentsList}.columns.naqel.values.Not added"] = "Not added",
        [$"tables.{TorrentsList}.columns.progress.title"] = "Progress",
        [$"tables.{TorrentsList}.columns.account.title"] = "Account",
        [$"tables.{DownloadsList}.title"] = "Downloads",
        [$"tables.{DownloadsList}.columns.name.title"] = "Name",
        [$"tables.{DownloadsList}.columns.size.title"] = "Size",
        [$"tables.{DownloadsList}.columns.added.title"] = "Date",
        [$"tables.{DownloadsList}.columns.state.title"] = "Status",
        [$"tables.{DownloadsList}.columns.state.values.Ready"] = "Ready",
        [$"tables.{DownloadsList}.columns.naqel.title"] = "Naqel",
        [$"tables.{DownloadsList}.columns.naqel.values.Added"] = "Added",
        [$"tables.{DownloadsList}.columns.naqel.values.Not added"] = "Not added",
        [$"tables.{DownloadsList}.columns.account.title"] = "Account"
    };

    private readonly SemaphoreSlim _reading = new(1, 1);
    private Reading? _read;

    /// <summary>Shows the page, hands entries over, or deletes them.</summary>
    /// <exception cref="ArgumentException">Entries that aren't there any more, or a button that isn't there</exception>
    /// <exception cref="TransferException">Real-Debrid can't be asked, or refuses, saying why</exception>
    public async Task<PageResponse> ShowAsync(PageRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Action == DeleteAction)
        {
            // As it is now, so what was handed out of a torrent meanwhile goes with it
            Volatile.Write(ref _read, null);
        }
        var contents = await ReadAsync(cancellationToken).ConfigureAwait(false);
        switch (request.Action)
        {
            case null:
                return new PageResponse { View = ViewOf(contents, request.Values) };
            case AddAction:
                return new PageResponse { Links = [.. Chosen(contents, request.Rows).Select(entry => entry.Link)], Resolver = RealDebridApi.Service };
            case DeleteAction:
                await DeleteAsync(Chosen(contents, request.Rows), cancellationToken).ConfigureAwait(false);
                return new PageResponse { View = ViewOf(await ReadAsync(cancellationToken).ConfigureAwait(false), request.Values), Message = texts.Of("deleted") };
            default:
                throw new ArgumentException(texts.Of("unknownAction", ("action", request.Action)));
        }
    }

    private List<Entry> Chosen(IReadOnlyList<Contents> contents, IReadOnlyList<string> rows)
    {
        var entries = contents.SelectMany(EntriesOf).ToDictionary(entry => entry.Id, StringComparer.Ordinal);
        var chosen = rows.Select(row => entries.GetValueOrDefault(row)).OfType<Entry>().ToList();
        return chosen.Count > 0 ? chosen : throw new ArgumentException(texts.Of("entryGone"));
    }

    // With a torrent the entries of its files go too, as they're shown as one. What couldn't be deleted says why, once the
    // others are
    private async Task DeleteAsync(IReadOnlyList<Entry> entries, CancellationToken cancellationToken)
    {
        var failures = new List<TransferException>();
        try
        {
            await Parallel.ForEachAsync(entries, new ParallelOptions { MaxDegreeOfParallelism = DeletionsAtOnce, CancellationToken = cancellationToken }, async (entry, token) =>
            {
                try
                {
                    if (entry.Torrent is { } torrent)
                    {
                        await api.DeleteAsync(torrent, token).ConfigureAwait(false);
                    }
                    foreach (var download in entry.Downloads)
                    {
                        await api.DeleteDownloadAsync(download.Account, download.Id, token).ConfigureAwait(false);
                    }
                }
                catch (TransferException ex)
                {
                    lock (failures)
                    {
                        failures.Add(ex);
                    }
                }
            }).ConfigureAwait(false);
        }
        finally
        {
            Volatile.Write(ref _read, null);
        }
        if (failures.Count > 0)
        {
            throw new TransferException(entries.Count == 1 ? failures[0].Message : texts.Of("notAllDeleted", ("reason", failures[0].Message)), failures[0].Kind, failures[0].IsTransient, TransferSide.Source, innerException: failures[0]);
        }
    }

    private PluginView ViewOf(IReadOnlyList<Contents> contents, IReadOnlyDictionary<string, string> values)
    {
        var filter = values.GetValueOrDefault(FilterField) is (NotAdded or Added) and var chosen ? chosen : All;
        var name = values.GetValueOrDefault(NameField)?.Trim() ?? "";
        var entries = contents.SelectMany(EntriesOf).OrderByDescending(entry => entry.Added ?? DateTimeOffset.MinValue).ToLookup(entry => entry.Torrent != null);
        bool Matches(Entry entry) => (filter == All || entry.IsAdded == (filter == Added)) && (name.Length == 0 || entry.Name.Contains(name, StringComparison.CurrentCultureIgnoreCase));
        return new PluginView
        {
            Blocks =
            [
                .. contents.Select(ViewBlock (account) => account.Problem is { } problem ? NoticeOf(account.Account, problem) : new FactsBlock(FactsOf(account))),
                new FieldsBlock(
                [
                    new SettingDefinition(FilterField, Words[$"pages.{Key}.fields.{FilterField}.title"], SettingKind.Choice)
                    {
                        Choices = [All, NotAdded, Added], Default = filter,
                        ChoiceTitles = new[] { All, NotAdded, Added }.ToDictionary(choice => choice, choice => Words[$"pages.{Key}.fields.{FilterField}.choices.{choice}"])
                    },
                    new SettingDefinition(NameField, Words[$"pages.{Key}.fields.{NameField}.title"], SettingKind.Text) { Default = name }
                ]),
                ListOf(TorrentsList, [.. entries[true]], Matches, contents),
                ListOf(DownloadsList, [.. entries[false]], Matches, contents)
            ],
            RefreshOn = [FilterField, NameField]
        };
    }

    private static NoticeBlock NoticeOf(AccountInfo account, TransferException problem)
    {
        var arguments = new Dictionary<string, string> { ["name"] = account.Name };
        return new NoticeBlock(NoticeTone.Warning, EnglishOf("notices.unread.title", arguments)) { Text = problem.Message, Key = "notices.unread", Arguments = arguments };
    }

    // One of the two lists, there also when it's empty, which it then says, and whether that's only because of the filter
    private static GroupBlock ListOf(string list, IReadOnlyList<Entry> entries, Func<Entry, bool> matches, IReadOnlyList<Contents> contents)
    {
        var found = entries.Where(matches).ToList();
        List<ViewBlock> blocks = [found.Count > 0 ? TableOf(list, [.. found.Take(Most)], contents) : TextOf($"texts.{list}.{(entries.Count == 0 ? "none" : "noMatch")}")];
        if (found.Count > Most)
        {
            blocks.Add(TextOf("texts.newest", ("shown", Most), ("count", found.Count)));
        }
        return new GroupBlock(list, Words[$"groups.{list}.title"], blocks);
    }

    private static TextBlock TextOf(string key, params (string Name, int Value)[] arguments)
    {
        var values = arguments.ToDictionary(argument => argument.Name, argument => argument.Value.ToString(CultureInfo.InvariantCulture));
        return new TextBlock(EnglishOf(key, values)) { Key = key, Arguments = values };
    }

    private static string EnglishOf(string key, Dictionary<string, string> arguments) =>
        arguments.Aggregate(Words[key], (text, argument) => text.Replace($"{{{argument.Key}}}", argument.Value, StringComparison.Ordinal));

    private static IReadOnlyList<Fact> FactsOf(Contents account)
    {
        static string TitleOf(string fact) => Words[$"facts.{fact}.title"];
        return
        [
            Fact.TextOf("account", TitleOf("account"), account.State!.Name),
            account.State.PremiumUntil is { } until
                ? Fact.NumberOf("premium", TitleOf("premium"), FactKind.Time, until.ToUnixTimeSeconds())
                : Fact.TextOf("type", TitleOf("type"), "Free"),
            Fact.NumberOf("active", TitleOf("active"), FactKind.Count, account.Torrents.Count(torrent => StateOf(torrent.State) is "Downloading" or "Queued" or "Processing" or "Retrieving metadata"))
        ];
    }

    // How far Real-Debrid is only while there's one it isn't done with, and whose an entry is only with several accounts
    private static TableBlock TableOf(string list, IReadOnlyList<Entry> entries, IReadOnlyList<Contents> contents)
    {
        var names = contents.ToDictionary(account => account.Account.Id, account => account.Account.Name, StringComparer.Ordinal);
        TableColumn ColumnOf(string column, FactKind kind) => new(column, Words[$"tables.{list}.columns.{column}.title"], kind);
        List<(TableColumn Column, Func<Entry, TableCell> CellOf)> columns =
        [
            (ColumnOf("name", FactKind.Text), entry => TableCell.TextOf(entry.Name)),
            (ColumnOf("size", FactKind.Bytes), entry => new TableCell { Number = entry.Length }),
            (ColumnOf("added", FactKind.Time), entry => new TableCell { Number = entry.Added?.ToUnixTimeSeconds() }),
            (ColumnOf("state", FactKind.Text), entry => TableCell.TextOf(entry.State)),
            (ColumnOf("naqel", FactKind.Text), entry => TableCell.TextOf(entry.IsAdded ? "Added" : "Not added"))
        ];
        if (entries.Any(entry => entry.Progress != null))
        {
            columns.Add((ColumnOf("progress", FactKind.Percent), entry => new TableCell { Number = entry.Progress }));
        }
        if (contents.Count > 1)
        {
            columns.Add((ColumnOf("account", FactKind.Text), entry => TableCell.TextOf(names[entry.Account])));
        }
        var copy = list == TorrentsList ? CopyMagnetAction : CopyDownloadAction;
        TableRow RowOf(Entry entry) => new(entry.Id, [.. columns.Select(column => column.CellOf(entry))])
        {
            CopyTexts = entry.CopyLink is { } link ? new Dictionary<string, string> { [copy] = link } : []
        };
        return new TableBlock(list, Words[$"tables.{list}.title"], [.. columns.Select(column => column.Column)], [.. entries.Select(RowOf)])
        {
            Actions =
            [
                new ViewAction(AddAction, Words[$"pages.{Key}.actions.{AddAction}.title"]),
                new ViewAction(copy, Words[$"pages.{Key}.actions.{copy}.title"]) { Copies = true },
                new ViewAction(DeleteAction, Words[$"pages.{Key}.actions.{DeleteAction}.title"]) { Kind = ActionKind.Danger, Confirm = Words[$"pages.{Key}.actions.{DeleteAction}.confirm"] }
            ],
            Selectable = true
        };
    }

    // The torrents, each with the entries its files have among the downloads, and then the other downloads, each file once.
    // What another resolver transfers, such as BitTorrent the same torrent, isn't added from here
    private List<Entry> EntriesOf(Contents account)
    {
        var there = transfers.All.Where(transfer => transfer.Resolver == RealDebridApi.Service).ToList();
        var transferIds = there.Select(transfer => transfer.Id).ToHashSet(StringComparer.Ordinal);
        var references = there.Select(transfer => transfer.Reference).ToList();
        var links = references.Select(link => link.AbsoluteUri).ToHashSet(StringComparer.Ordinal);
        var ids = references.Select(Torrents.IdOf).OfType<string>().ToHashSet(StringComparer.Ordinal);
        var hashes = references.Select(HashOf).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        var files = handedOut.Files;
        var downloads = account.Downloads.ToLookup(download => download.Link.AbsoluteUri, StringComparer.Ordinal);
        bool IsAdded(string file) => links.Contains(file) || downloads[file].Any(download => files.Contains(download.Id));

        var entries = new List<Entry>();
        var ofTorrents = new HashSet<string>(StringComparer.Ordinal);
        foreach (var torrent in account.Torrents)
        {
            var (forATransfer, onlyLookedAt) = torrents.UseOf(torrent.Torrent, transferIds);
            if (onlyLookedAt)
            {
                continue;
            }
            var its = torrent.Links.Select(link => link.AbsoluteUri).Distinct(StringComparer.Ordinal).ToList();
            ofTorrents.UnionWith(its);
            var state = StateOf(torrent.State);
            entries.Add(new Entry($"torrent:{account.Account.Id}:{torrent.Torrent.Id}", account.Account.Id, torrent.Name, torrent.Length, torrent.Added, state,
                state is "Ready" or "Failed" ? null : torrent.Progress / 100.0, Torrents.LinkOf(torrent.Torrent.Id, torrent.Name),
                forATransfer || ids.Contains(torrent.Torrent.Id) || hashes.Contains(torrent.Hash) || its.Count > 0 && its.All(IsAdded))
            {
                Torrent = torrent.Torrent,
                CopyLink = torrent.Hash.Length > 0 ? Torrents.MagnetOf(torrent.Hash, torrent.Name).OriginalString : null,
                Downloads = [.. its.SelectMany(file => downloads[file])]
            });
        }
        foreach (var file in downloads.Where(file => !ofTorrents.Contains(file.Key)))
        {
            // Known by the first of its entries, which stays the same as it's handed out again, and shown as in the last
            List<ListedDownload> handed = [.. file.OrderBy(download => download.Added ?? DateTimeOffset.MinValue)];
            var last = handed[^1];
            entries.Add(new Entry($"download:{account.Account.Id}:{handed[0].Id}", account.Account.Id, last.Name, last.Length, last.Added, "Ready", null, last.Link, IsAdded(file.Key)) { Downloads = handed, CopyLink = last.Download?.AbsoluteUri });
        }
        return entries;
    }

    // A torrent's status there, as the page words it
    private static string StateOf(string state) => state switch
    {
        "downloaded" => "Ready",
        "downloading" => "Downloading",
        "queued" => "Queued",
        "compressing" or "uploading" => "Processing",
        "magnet_conversion" => "Retrieving metadata",
        "waiting_files_selection" => "Awaiting file selection",
        _ => "Failed"
    };

    // What a magnet link's torrent is known by
    private static string? HashOf(Uri reference)
    {
        const string Start = "urn:btih:";
        if (reference.Scheme != "magnet")
        {
            return null;
        }
        var at = reference.OriginalString.IndexOf(Start, StringComparison.OrdinalIgnoreCase);
        return at < 0 ? null : reference.OriginalString[(at + Start.Length)..].Split('&')[0];
    }

    // What the accounts hold, asked anew once it's a while old: the page is asked for every few seconds while it's open. A failure
    // is said again for a moment too, rather than asking a service that's down or was asked for too much
    private async Task<IReadOnlyList<Contents>> ReadAsync(CancellationToken cancellationToken)
    {
        await _reading.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var known = accounts.OfService(RealDebridApi.Service);
            if (known.Count == 0)
            {
                throw new TransferException(texts.Of("notSignedIn"), TransferErrorKind.Unauthorized, side: TransferSide.Source);
            }
            var read = Volatile.Read(ref _read);
            if (read == null || !read.Contents.Select(account => account.Account).SequenceEqual(known) || time.GetUtcNow() - read.At >= (read.Contents.Any(account => account.Problem != null) ? Patience : Fresh))
            {
                var contents = await Task.WhenAll(known.Select(account => ReadAsync(account, cancellationToken))).ConfigureAwait(false);
                Volatile.Write(ref _read, read = new Reading(time.GetUtcNow(), contents));
            }
            // With one account, or none that can be read, there's nothing else to show
            return read.Contents.Any(account => account.Problem == null) ? read.Contents : throw read.Contents[0].Problem!;
        }
        finally
        {
            _reading.Release();
        }
    }

    private async Task<Contents> ReadAsync(AccountInfo account, CancellationToken cancellationToken)
    {
        try
        {
            var state = api.AccountAsync(account, cancellationToken);
            var there = api.TorrentsAsync(account, cancellationToken);
            var downloads = api.DownloadsAsync(account, cancellationToken);
            await Task.WhenAll(state, there, downloads).ConfigureAwait(false);
            return new Contents(account, await state.ConfigureAwait(false), await there.ConfigureAwait(false), await downloads.ConfigureAwait(false), null);
        }
        catch (TransferException ex)
        {
            return new Contents(account, null, [], [], ex);
        }
    }

    private sealed record Reading(DateTimeOffset At, IReadOnlyList<Contents> Contents);

    // What one account holds, or why it can't be read
    private sealed record Contents(AccountInfo Account, AccountState? State, IReadOnlyList<ListedTorrent> Torrents, IReadOnlyList<ListedDownload> Downloads, TransferException? Problem);

    // One thing in an account, as the page lists it
    private sealed record Entry(string Id, string Account, string Name, long? Length, DateTimeOffset? Added, string State, double? Progress, Uri Link, bool IsAdded)
    {
        public TorrentId? Torrent { get; init; }

        public IReadOnlyList<ListedDownload> Downloads { get; init; } = [];

        // A torrent's magnet link, or where a download can be had
        public string? CopyLink { get; init; }
    }
}
