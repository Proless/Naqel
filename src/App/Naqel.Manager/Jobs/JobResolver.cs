using Naqel.Plugins;

namespace Naqel.Manager;

/// <summary>
/// A resolver as jobs go to it: an engine, for the links it takes itself, or a plugin's <see cref="TransferResolver"/>, whose
/// jobs Naqel's own engine runs.
/// </summary>
public sealed class JobResolver
{
    internal JobResolver(ITransferEngine engine, TransferResolver? added = null)
    {
        Engine = engine;
        Added = added;
    }

    /// <summary>Its name, which its jobs keep (<see cref="JobInfo.Resolver"/>).</summary>
    public string Name => Added?.Name ?? Engine.Name;

    /// <summary>Its name, to show, in English.</summary>
    public string Title => Added?.Title ?? Engine.Title;

    /// <summary>The engine that runs its jobs.</summary>
    public ITransferEngine Engine { get; }

    /// <summary>What a plugin added, or <c>null</c> for an engine.</summary>
    public TransferResolver? Added { get; }

    /// <summary>Whether the user can choose it for a link it doesn't know (<see cref="EngineCapabilities.AcceptsAnyLink"/>).</summary>
    public bool AcceptsAnyLink => Added == null && Engine.Capabilities.AcceptsAnyLink;

    /// <summary>The settings a job of it can have of its own.</summary>
    public IReadOnlyList<SettingDefinition> JobSettings => PluginGuard.Ask<IReadOnlyList<SettingDefinition>>(Engine, nameof(ITransferEngine.JobSettings), () => Engine.JobSettings, otherwise: []);

    /// <summary>
    /// Why a job of it can't have <paramref name="settings"/>: a setting that isn't one of its jobs', or a value its kind
    /// can't have; <c>null</c> when it can.
    /// </summary>
    public string? ValidateSettings(IReadOnlyDictionary<string, string> settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        foreach (var (key, value) in settings)
        {
            var definition = JobSettings.FirstOrDefault(setting => setting.Key == key);
            if (definition == null)
            {
                return $"The resolver {Name} has no setting {key} for a job";
            }
            if (!SettingValues.Fits(definition, value))
            {
                return $"A job's setting {key} can't be {value}";
            }
        }
        return null;
    }

    /// <summary>
    /// Whether it takes a transfer when it's chosen for it.
    /// </summary>
    /// <param name="reference">The link</param>
    /// <param name="destination">Where it goes, or <c>null</c> while that isn't known, as before the rules said</param>
    public bool CanHandle(Uri reference, Uri? destination = null) =>
        (Added?.Sources?.Takes(reference) ?? PluginGuard.Ask(Engine, nameof(ITransferEngine.CanHandle), () => Engine.CanHandle(reference), otherwise: false))
        && (Added?.Targets == null || destination != null && Added.Targets.Takes(destination));

    /// <summary>Whether it takes a transfer while no resolver is chosen for it, when it's its turn.</summary>
    public bool HandlesAutomatically(Uri reference, Uri? destination = null) => CanHandle(reference, destination)
        && (Added?.HandlesAutomatically is not { } automatically || PluginGuard.Ask(automatically, nameof(TransferResolver.HandlesAutomatically), () => automatically(reference), otherwise: false));

    /// <summary>Where a job for <paramref name="reference"/> gets its content from, as it says.</summary>
    internal JobHost? HostOf(Uri reference) => Added?.Sources is { } sources
        ? sources is ISiteHost site ? PluginGuard.Ask(site, nameof(ISiteHost.HostOf), () => site.HostOf(reference), otherwise: null) : null
        : PluginGuard.Ask(Engine, nameof(ITransferEngine.HostOf), () => Engine.HostOf(reference), otherwise: null);

    /// <summary>What it finds at a link before a job is added for it (<see cref="ITransferEngine.InspectAsync"/>).</summary>
    public Task<PluginView?> InspectAsync(Uri reference, IReadOnlyDictionary<string, string> settings, CancellationToken cancellationToken) =>
        Added?.Sources is { } sources && Engine is NaqelEngine own ? own.InspectWithAsync(sources, reference, cancellationToken) : Engine.InspectAsync(reference, settings, cancellationToken);
}
