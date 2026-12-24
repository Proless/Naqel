using Naqel.Storage;

namespace Naqel.Plugins;

/// <summary>
/// Where a plugin registers what it brings, while Naqel loads it.
/// </summary>
public interface IPluginRegistry
{
    /// <summary>
    /// Adds a resolver for references, such as links, into sources. Resolvers are asked site ones first, then format
    /// ones, then protocol ones, and within a role in the order plugins and their calls added them.
    /// </summary>
    void AddSourceResolver(ISourceResolver resolver, ResolverRole role);

    /// <summary>
    /// Adds a resolver for destinations into targets, ordered as source resolvers are.
    /// </summary>
    void AddTargetResolver(ITargetResolver resolver, ResolverRole role);

    /// <summary>
    /// Adds a resolver the user can choose for a transfer by its name. While they choose none, a link goes to the first that
    /// takes it, in the order the user's settings have the resolvers in.
    /// </summary>
    void AddResolver(TransferResolver resolver);

    /// <summary>
    /// Adds a kind of storage that storage locations can use, such as a cloud drive; <paramref name="create"/> makes
    /// one from a location's settings, such as which account and folder.
    /// </summary>
    /// <param name="kind">The kind's stable name, such as <c>dropbox</c></param>
    /// <param name="title">The kind's name, to show</param>
    /// <param name="settings">What a location of this kind needs to be set up</param>
    /// <param name="create">Makes a storage from a location's values for <paramref name="settings"/></param>
    void AddStorageKind(string kind, string title, IReadOnlyList<SettingDefinition> settings, Func<IReadOnlyDictionary<string, string>, IStorage> create);

    /// <summary>
    /// Adds a kind of storage as <see cref="AddStorageKind(string, string, IReadOnlyList{SettingDefinition}, Func{IReadOnlyDictionary{string, string}, IStorage})"/>
    /// does, whose settings are made ready before a location is added or changed, such as with a server's host key
    /// learned on first use.
    /// </summary>
    /// <param name="kind">The kind's stable name, such as <c>sftp</c></param>
    /// <param name="title">The kind's name, to show</param>
    /// <param name="settings">What a location of this kind needs to be set up</param>
    /// <param name="create">Makes a storage from a location's values for <paramref name="settings"/></param>
    /// <param name="prepare">The location's values as they're kept, from those given, checked and with their defaults;
    /// only <paramref name="settings"/>' are kept. It throws <see cref="ArgumentException"/> where the location can't be,
    /// saying why.</param>
    void AddStorageKind(string kind, string title, IReadOnlyList<SettingDefinition> settings, Func<IReadOnlyDictionary<string, string>, IStorage> create,
        Func<IReadOnlyDictionary<string, string>, CancellationToken, Task<IReadOnlyDictionary<string, string>>> prepare);

    /// <summary>
    /// Adds an engine, for protocols such as BitTorrent. Engines are offered new jobs before Naqel's own.
    /// </summary>
    void AddEngine(ITransferEngine engine);

    /// <summary>
    /// Adds an observer of the jobs' events.
    /// </summary>
    void AddObserver(IJobObserver observer);

    /// <summary>
    /// Adds a step that runs when a job's content is complete.
    /// </summary>
    void AddCompletionStep(ICompletionStep completionStep);

    /// <summary>
    /// Adds a way to sign in to a service, such as a cloud drive.
    /// </summary>
    void AddAccountProvider(IAccountProvider provider);

    /// <summary>
    /// Describes the plugin's settings, which both UIs show and the plugin reads through <see cref="IPluginContext.Settings"/>.
    /// </summary>
    void AddSettings(IReadOnlyList<SettingDefinition> settings);

    /// <summary>
    /// Describes the plugin's settings, as <see cref="AddSettings(IReadOnlyList{SettingDefinition})"/> does, with a
    /// check of their values together: whenever the user saves some, Naqel has the plugin check every setting's value
    /// as it would be, with the defaults, before keeping any.
    /// </summary>
    /// <param name="settings">The settings</param>
    /// <param name="check">Checks the values, by key, and throws an <see cref="ArgumentException"/> that says, in
    /// Naqel's language, what's wrong, such as a URL that isn't one</param>
    void AddSettings(IReadOnlyList<SettingDefinition> settings, Action<IReadOnlyDictionary<string, string>> check);

    /// <summary>
    /// Adds a group of the plugin's settings, which the UIs show as a section of its own, such as its network's.
    /// </summary>
    void AddSettingGroup(SettingGroup group);

    /// <summary>
    /// Adds something the user can have the plugin do from its settings, or from an entry's of one of its kinds of
    /// entry, added before it (<see cref="PluginAction.EntryKind"/>), such as sending a test notification.
    /// </summary>
    /// <param name="action">The action</param>
    /// <param name="run">Runs it with the values typed, saved or not, by key, with the defaults, a secret not typed again
    /// as it's kept, and, for an entry's, only those that apply; it answers what happened, in Naqel's language, such as
    /// <c>Sent</c>, or throws an exception that says what went wrong, an <see cref="ArgumentException"/> for values it
    /// refuses</param>
    void AddAction(PluginAction action, Func<IReadOnlyDictionary<string, string>, CancellationToken, Task<string>> run);

    /// <summary>
    /// Adds a kind of entry the user keeps a list of, such as webhooks, each with its own values for the kind's
    /// settings; both UIs list them with the plugin's settings, and the plugin reads them through
    /// <see cref="IPluginContext.Entries"/>.
    /// </summary>
    /// <param name="kind">The kind</param>
    /// <param name="check">Checks an entry's values, with the defaults and only those that apply, before it's kept, and
    /// throws an <see cref="ArgumentException"/> that says, in Naqel's language, what's wrong, such as a URL that isn't
    /// one; <c>null</c> for no check beyond the settings' own</param>
    void AddEntryKind(EntryKind kind, Action<IReadOnlyDictionary<string, string>>? check = null);

    /// <summary>
    /// Adds a page of the plugin's own, which the UIs list with their sections, such as a search.
    /// </summary>
    /// <param name="page">The page</param>
    /// <param name="show">Answers what it's asked (<see cref="PageRequest"/>): to show the page, with what's typed in
    /// its fields, or to do what one of its buttons says; it throws an exception that says, in Naqel's language, what
    /// went wrong, an <see cref="ArgumentException"/> for what's typed that it refuses</param>
    void AddPage(PluginPage page, Func<PageRequest, CancellationToken, Task<PageAnswer>> show);
}
