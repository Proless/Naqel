namespace Naqel.Plugins;

/// <summary>
/// Where a plugin registers what it brings, while Naqel loads it.
/// </summary>
public interface IPluginRegistry
{
    /// <summary>
    /// Adds a resolver, which says how to get at what links lead to, or at destinations.
    /// </summary>
    /// <remarks>
    /// One with a name is there for the user to choose for a transfer. While they choose none, a link goes to the first that
    /// takes it: those with a name and the engines in the order the user's settings have them in, and then those without one,
    /// by their <see cref="TransferResolver.Role"/>.
    /// </remarks>
    void AddResolver(TransferResolver resolver);

    /// <summary>
    /// Adds a kind of storage that storage locations can use, such as a cloud drive.
    /// </summary>
    void AddStorageKind(StorageKind kind);

    /// <summary>
    /// Adds an engine, for protocols such as BitTorrent. Engines are offered new transfers before Naqel's own.
    /// </summary>
    void AddEngine(ITransferEngine engine);

    /// <summary>
    /// Adds an observer of the transfers' events.
    /// </summary>
    void AddObserver(ITransferObserver observer);

    /// <summary>
    /// Adds a way to sign in to a service, such as a cloud drive.
    /// </summary>
    void AddAccountProvider(IAccountProvider provider);

    /// <summary>
    /// Describes the plugin's settings.
    /// </summary>
    void AddSettings(SettingSet settings);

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
    /// <param name="show">Responds to a <see cref="PageRequest"/>: to show the page, with what's typed in
    /// its fields, or to do what one of its buttons says; it throws an exception that says, in Naqel's language, what
    /// went wrong, an <see cref="ArgumentException"/> for what's typed that it refuses</param>
    void AddPage(PluginPage page, Func<PageRequest, CancellationToken, Task<PageResponse>> show);

    /// <summary>
    /// Adds work of the plugin's own, such as watching a service for something new: it starts once Naqel is ready, its transfers and
    /// accounts with it, and runs until it's done, the plugin is unloaded or Naqel stops.
    /// </summary>
    /// <param name="run">The work, which ends soon after its token is canceled: Naqel waits ten seconds for it, and goes on
    /// without it then. If the plugin stays after all, as a transfer started using it meanwhile, it's run again. What it throws is
    /// shown with the plugin, and it isn't run again by itself.</param>
    void AddBackgroundWork(Func<CancellationToken, Task> run);
}
