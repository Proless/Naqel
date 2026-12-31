namespace Naqel.Contracts;

/// <summary>
/// Everything the user can do with Naqel, on this computer or on a server. <c>Naqel.Application</c> implements it
/// in-process, and <c>Naqel.Client</c> over a server's API, so a UI that uses only this works with either.
/// </summary>
/// <remarks>
/// Operations throw <see cref="NaqelException"/> when they can't be done, with a <see cref="NaqelErrorCode"/> that
/// says why.
/// </remarks>
public interface INaqel
{
    /// <summary>Transfers: adding, pausing, resuming, removing and limiting them.</summary>
    ITransferOperations Transfers { get; }

    /// <summary>Storage locations: the places transfers save to and read from.</summary>
    ILocationOperations Locations { get; }

    /// <summary>The prompts waiting for the user's response.</summary>
    IPromptOperations Prompts { get; }

    /// <summary>The user's accounts with services.</summary>
    IAccountOperations Accounts { get; }

    /// <summary>Plugins: what's loaded, the catalog, and plugin settings.</summary>
    IPluginOperations Plugins { get; }

    /// <summary>
    /// The engines that run transfers: Naqel's own, and those plugins bring, such as BitTorrent.
    /// </summary>
    IEngineOperations Engines { get; }

    /// <summary>
    /// The resolvers, which say how Naqel gets at what a link leads to, to choose one for a transfer.
    /// </summary>
    IResolverOperations Resolvers { get; }

    /// <summary>
    /// The files of the user's own device, which transfers read as whoever has them sends them.
    /// </summary>
    IDeviceFileOperations DeviceFiles { get; }

    /// <summary>Naqel's own settings.</summary>
    ISettingsOperations Settings { get; }

    /// <summary>
    /// Which Naqel this is: its version, and the versions of these contracts it supports.
    /// </summary>
    Task<NaqelInfo> GetInfoAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// The events that report changes, from now on, until <paramref name="cancellationToken"/> stops them. Reading
    /// them too slowly ends them with <see cref="NaqelErrorCode.FellBehind"/>, after which a UI lists what it shows
    /// again and subscribes anew.
    /// </summary>
    IAsyncEnumerable<NaqelEvent> SubscribeAsync(CancellationToken cancellationToken = default);
}
