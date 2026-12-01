using System.Collections.ObjectModel;
using System.Reactive.Linq;
using DynamicData;
using Naqel.Contracts;
using Naqel.Storage;
using ReactiveUI.SourceGenerators;

namespace Naqel.Presentation;

/// <summary>
/// The storage locations, and adding one of any kind a plugin offers, with the settings that kind needs.
/// </summary>
public sealed partial class LocationsViewModel : ViewModel, IDisposable
{
    private const string FolderKind = "folder";

    private readonly INaqel _naqel;
    private readonly MainViewModel _main;
    private readonly SourceList<SettingEditorViewModel> _newSettings = new();
    private readonly ReadOnlyObservableCollection<SettingEditorViewModel> _newSettingsView;
    private readonly IObservable<bool> _canAdd;
    private readonly IObservable<bool> _canRemove;

    internal LocationsViewModel(INaqel naqel, MainViewModel main)
    {
        _naqel = naqel;
        _main = main;
        _newSettings.Connect().Bind(out _newSettingsView).Subscribe();

        // The new location's settings are those of its kind
        this.WhenAnyValue(static x => x.NewKind).Subscribe(ShowSettings);

        // A name no location has, a kind, and every setting that kind needs
        var settingsValid = _newSettings.Connect().AutoRefresh(static setting => setting.IsValid).QueryWhenChanged()
            .Select(static settings => settings.All(static setting => setting.IsValid)).StartWith(true);
        var names = Observable.FromEventPattern(Locations, nameof(Locations.CollectionChanged)).Select(_ => 0).StartWith(0);
        _canAdd = this.WhenAnyValue(static x => x.NewName, static x => x.NewKind)
            .CombineLatest(settingsValid, names, (values, valid, _) =>
                values.Property1.Trim() is { Length: > 0 } name && values.Property2 != null && valid
                && Locations.All(location => !string.Equals(location.Name, name, StringComparison.OrdinalIgnoreCase)));
        _canRemove = this.WhenAnyValue(static x => x.Selected).Select(static location => location != null);
        ShowErrorsOf(AddCommand, RemoveCommand);
    }

    /// <summary>The storage locations.</summary>
    public ObservableCollection<LocationInfo> Locations { get; } = [];

    /// <summary>The kinds of storage a location can be.</summary>
    public ObservableCollection<StorageKindInfo> Kinds { get; } = [];

    /// <summary>The location selected, or <c>null</c>.</summary>
    [Reactive]
    public partial LocationInfo? Selected { get; set; }

    /// <summary>The new location's name.</summary>
    [Reactive]
    public partial string NewName { get; set; } = "";

    /// <summary>The new location's kind.</summary>
    [Reactive]
    public partial StorageKindInfo? NewKind { get; set; }

    /// <summary>What happens when a file is already there.</summary>
    [Reactive]
    public partial WriteMode NewMode { get; set; } = WriteMode.Overwrite;

    /// <summary>The choices for <see cref="NewMode"/>.</summary>
    public IReadOnlyList<WriteMode> Modes { get; } = Enum.GetValues<WriteMode>();

    /// <summary>The settings the new location's kind needs.</summary>
    public ReadOnlyObservableCollection<SettingEditorViewModel> NewSettings => _newSettingsView;

    internal async Task LoadAsync()
    {
        var locations = await _naqel.Locations.ListAsync().ConfigureAwait(true);
        var kinds = await _naqel.Locations.ListKindsAsync().ConfigureAwait(true);
        Locations.Clear();
        foreach (var location in locations)
        {
            Locations.Add(location);
        }
        var kind = NewKind?.Kind;
        Kinds.Clear();
        foreach (var each in kinds)
        {
            Kinds.Add(each);
        }
        NewKind = Kinds.FirstOrDefault(each => each.Kind == kind) ?? Kinds.FirstOrDefault();
    }

    /// <summary>Lets go of the new location's settings.</summary>
    public void Dispose() => _newSettings.Dispose();

    // A folder's path can be picked, where this Naqel saves to this computer's folders
    private void ShowSettings(StorageKindInfo? kind)
    {
        var browse = kind?.Kind == FolderKind && _main.Info?.LocalFiles == true ? _main.Services : null;
        _newSettings.Edit(settings =>
        {
            settings.Clear();
            settings.AddRange(kind?.Settings.Select(definition =>
                new SettingEditorViewModel(definition, value: null, browse: definition.Key == "path" ? browse : null)) ?? []);
        });
    }

    [ReactiveCommand(CanExecute = nameof(_canAdd))]
    private async Task AddAsync()
    {
        var settings = _newSettings.Items.Where(setting => setting.Result != null).ToDictionary(setting => setting.Definition.Key, setting => setting.Result!);
        await _naqel.Locations.AddAsync(new AddLocationRequest(NewName.Trim(), NewKind!.Kind) { Mode = NewMode, Settings = settings }).ConfigureAwait(true);
        NewName = "";
        ShowSettings(NewKind);
    }

    [ReactiveCommand(CanExecute = nameof(_canRemove))]
    private async Task RemoveAsync()
    {
        if (Selected is { } location && await _main.ConfirmAsync("Remove location", $"Remove {location.Name}? Jobs that save to it fail when they next need it; its files stay.").ConfigureAwait(true))
        {
            await _naqel.Locations.RemoveAsync(location.Name).ConfigureAwait(true);
        }
    }
}

/// <summary>
/// The plugins: those loaded, failed or waiting for a restart, the catalog, and each plugin's settings.
/// </summary>
public sealed partial class PluginsViewModel : ViewModel, IDisposable
{
    private readonly INaqel _naqel;
    private readonly SourceList<SettingEditorViewModel> _settings = new();
    private readonly ReadOnlyObservableCollection<SettingEditorViewModel> _settingsView;
    private readonly IObservable<bool> _canSaveSettings;
    private readonly IObservable<bool> _canRemove;
    private IReadOnlyList<PluginPackage> _found = [];

    internal PluginsViewModel(INaqel naqel)
    {
        _naqel = naqel;
        _settings.Connect().Bind(out _settingsView).Subscribe();

        // The selected plugin's settings; choosing another drops the one still loading
        Observable.Switch(this.WhenAnyValue(static x => x.Selected).Select(plugin => Observable.FromAsync(() => LoadSettingsAsync(plugin))))
            .Subscribe();

        // Saving needs a change, and every change valid; removing, a plugin not already going
        var settings = _settings.Connect().AutoRefresh(static setting => setting.Value).QueryWhenChanged().StartWith([]);
        _canSaveSettings = settings.CombineLatest(this.WhenAnyValue(static x => x.Selected), static (settings, plugin) =>
            plugin is { Status: PluginStatus.Loaded } && settings.Any(static setting => setting.IsChanged) && settings.All(static setting => setting.IsValid));
        _canRemove = this.WhenAnyValue(static x => x.Selected).Select(static plugin => plugin is { PendingRemoval: false });
        ShowErrorsOf(SaveSettingsCommand, SearchCommand, InstallCommand, RemoveCommand);
    }

    /// <summary>The plugins, without those built into Naqel.</summary>
    public ObservableCollection<PluginInfo> Plugins { get; } = [];

    /// <summary>Whether a plugin is installed or removed on the next start.</summary>
    [Reactive]
    public partial bool RestartNeeded { get; private set; }

    /// <summary>The plugin selected, or <c>null</c>.</summary>
    [Reactive]
    public partial PluginInfo? Selected { get; set; }

    /// <summary>The selected plugin's settings.</summary>
    public ReadOnlyObservableCollection<SettingEditorViewModel> Settings => _settingsView;

    /// <summary>What to search the catalog for.</summary>
    [Reactive]
    public partial string Query { get; set; } = "";

    /// <summary>What the catalog found, each with whether it can be installed.</summary>
    public ObservableCollection<FoundPlugin> Found { get; } = [];

    internal async Task LoadAsync()
    {
        var plugins = await _naqel.Plugins.ListAsync().ConfigureAwait(true);
        var selected = Selected?.Id;
        Plugins.Clear();
        foreach (var plugin in plugins.Where(plugin => !plugin.BuiltIn))
        {
            Plugins.Add(plugin);
        }
        RestartNeeded = plugins.Any(plugin => plugin.Status == PluginStatus.Pending || plugin.PendingRemoval || plugin.PendingVersion != null);
        Selected = Plugins.FirstOrDefault(plugin => plugin.Id == selected);
        ShowFound();
    }

    /// <summary>Lets go of the plugin's settings.</summary>
    public void Dispose() => _settings.Dispose();

    // A plugin's settings can't be listed while it isn't loaded
    private async Task LoadSettingsAsync(PluginInfo? plugin)
    {
        _settings.Clear();
        if (plugin is not { Status: PluginStatus.Loaded })
        {
            return;
        }
        try
        {
            var values = await _naqel.Plugins.GetSettingsAsync(plugin.Id).ConfigureAwait(true);
            if (Selected?.Id == plugin.Id)
            {
                _settings.Edit(settings =>
                {
                    settings.Clear();
                    settings.AddRange(values.Select(value => new SettingEditorViewModel(value.Definition, value.Value, value.IsSet)));
                });
            }
        }
        catch (NaqelException ex)
        {
            Error = ex.Message;
        }
    }

    // What the catalog found, against what's installed: the version installed, or coming, isn't offered again
    private void ShowFound()
    {
        Found.Clear();
        foreach (var package in _found)
        {
            var installed = Plugins.FirstOrDefault(plugin => plugin.Id == package.Id);
            var current = installed != null && (installed.Version == package.Version || installed.PendingVersion == package.Version);
            Found.Add(new FoundPlugin(package, package.Compatible && !current, current ? "Installed" : installed != null ? "Update" : "Install"));
        }
    }

    [ReactiveCommand(CanExecute = nameof(_canSaveSettings))]
    private async Task SaveSettingsAsync()
    {
        if (Selected is { } plugin)
        {
            foreach (var setting in _settings.Items.Where(setting => setting.IsChanged).ToList())
            {
                await _naqel.Plugins.SetSettingAsync(plugin.Id, setting.Definition.Key, setting.Result).ConfigureAwait(true);
            }
            await LoadSettingsAsync(plugin).ConfigureAwait(true);
        }
    }

    [ReactiveCommand]
    private async Task SearchAsync()
    {
        _found = await _naqel.Plugins.SearchAsync(Query.Trim()).ConfigureAwait(true);
        ShowFound();
    }

    [ReactiveCommand]
    private Task InstallAsync(FoundPlugin? found) =>
        found is { CanInstall: true } ? _naqel.Plugins.InstallAsync(found.Package.Id, found.Package.Version) : Task.CompletedTask;

    [ReactiveCommand(CanExecute = nameof(_canRemove))]
    private Task RemoveAsync() => Selected is { } plugin ? _naqel.Plugins.RemoveAsync(plugin.Id) : Task.CompletedTask;
}

/// <summary>
/// A package the catalog found, with what can be done with it.
/// </summary>
/// <param name="Package">The package</param>
/// <param name="CanInstall">Whether it can be installed: it fits this Naqel, and isn't the version installed already</param>
/// <param name="Action">What installing it does, as its button says: Install, Update or Installed</param>
public sealed record FoundPlugin(PluginPackage Package, bool CanInstall, string Action);

/// <summary>
/// The accounts, and signing in to and out of the services plugins offer.
/// </summary>
public sealed partial class AccountsViewModel : ViewModel
{
    private readonly INaqel _naqel;

    internal AccountsViewModel(INaqel naqel)
    {
        _naqel = naqel;
        ShowErrorsOf(SignInCommand, SignOutCommand);
    }

    /// <summary>The accounts signed in.</summary>
    public ObservableCollection<Plugins.AccountInfo> Accounts { get; } = [];

    /// <summary>The services an account can be signed in to.</summary>
    public ObservableCollection<ServiceInfo> Services { get; } = [];

    internal async Task LoadAsync()
    {
        var accounts = await _naqel.Accounts.ListAsync().ConfigureAwait(true);
        var services = await _naqel.Accounts.ListServicesAsync().ConfigureAwait(true);
        Accounts.Clear();
        foreach (var account in accounts)
        {
            Accounts.Add(account);
        }
        Services.Clear();
        foreach (var service in services)
        {
            Services.Add(service);
        }
    }

    // Signing in asks its questions as the jobs' are, in the dialog
    [ReactiveCommand]
    private Task SignInAsync(ServiceInfo? service) => service == null ? Task.CompletedTask : _naqel.Accounts.SignInAsync(service.Service);

    [ReactiveCommand]
    private Task SignOutAsync(Plugins.AccountInfo? account) => account == null ? Task.CompletedTask : _naqel.Accounts.SignOutAsync(account.Service, account.Id);
}

/// <summary>
/// Naqel's own settings, as typed until they're saved.
/// </summary>
public sealed partial class SettingsViewModel : ViewModel
{
    private readonly INaqel _naqel;
    private readonly IObservable<bool> _canSave;

    internal SettingsViewModel(INaqel naqel)
    {
        _naqel = naqel;

        // What's typed, as settings: saved only when they're valid and differ from those kept
        var typed = this.WhenAnyValue(static x => x.MaxActiveJobs, static x => x.ConnectionsPerJob, static x => x.LimitKilobytes)
            .CombineLatest(this.WhenAnyValue(static x => x.DefaultDestination, static x => x.PluginSources, static x => x.Kept),
                static (numbers, others) => (Numbers: numbers, Others: others));
        _canSave = typed.Select(static typed =>
            typed.Numbers.Property1 >= 1 && typed.Numbers.Property2 >= 1 && typed.Numbers.Property3 >= 0
            && (typed.Others.Property3 is not { } kept
                || kept.MaxActiveJobs != typed.Numbers.Property1 || kept.ConnectionsPerJob != typed.Numbers.Property2
                || kept.MaxBytesPerSecond != (long)(typed.Numbers.Property3 ?? 0) * 1000 || kept.DefaultDestination != typed.Others.Property1?.Uri
                || !kept.PluginSources.SequenceEqual(SourcesOf(typed.Others.Property2))));

        // A change after saving takes back the word that it was saved; Naqel reporting what was saved isn't one
        this.WhenAnyValue(static x => x.MaxActiveJobs, static x => x.ConnectionsPerJob, static x => x.LimitKilobytes)
            .Select(static _ => 0)
            .Merge(this.WhenAnyValue(static x => x.DefaultDestination, static x => x.PluginSources).Select(static _ => 0))
            .Skip(2)
            .Subscribe(_ => Saved = false);
        ShowErrorsOf(SaveCommand);
    }

    /// <summary>How many jobs may run at once.</summary>
    [Reactive]
    public partial decimal? MaxActiveJobs { get; set; }

    /// <summary>How many connections a new job uses.</summary>
    [Reactive]
    public partial decimal? ConnectionsPerJob { get; set; }

    /// <summary>The speed limit for all jobs together, in KB/s; 0 for none.</summary>
    [Reactive]
    public partial decimal? LimitKilobytes { get; set; }

    /// <summary>The places jobs can go by default.</summary>
    public ObservableCollection<DestinationChoice> Destinations { get; } = [];

    /// <summary>Where jobs go when none is chosen, or <c>null</c>.</summary>
    [Reactive]
    public partial DestinationChoice? DefaultDestination { get; set; }

    /// <summary>The catalog's sources, one per line.</summary>
    [Reactive]
    public partial string PluginSources { get; set; } = "";

    /// <summary>The desktop app's own options, or <c>null</c> where there are none.</summary>
    public DesktopOptionsViewModel? Desktop { get; init; }

    /// <summary>Whether the last save worked, to say so, until something changes again.</summary>
    [Reactive]
    public partial bool Saved { get; private set; }

    // The settings as Naqel keeps them
    [Reactive]
    private partial NaqelSettings? Kept { get; set; }

    internal async Task LoadAsync()
    {
        Apply(await _naqel.Settings.GetAsync().ConfigureAwait(true), await _naqel.Locations.ListAsync().ConfigureAwait(true));
    }

    internal void Apply(NaqelSettings settings, IReadOnlyList<LocationInfo>? locations = null)
    {
        MaxActiveJobs = settings.MaxActiveJobs;
        ConnectionsPerJob = settings.ConnectionsPerJob;
        LimitKilobytes = settings.MaxBytesPerSecond / 1000;
        PluginSources = string.Join(Environment.NewLine, settings.PluginSources);
        if (locations != null)
        {
            Destinations.Clear();
            foreach (var location in locations)
            {
                Destinations.Add(new DestinationChoice(location.Name, location.Uri));
            }
        }
        DefaultDestination = Destinations.FirstOrDefault(choice => choice.Uri == settings.DefaultDestination);
        Kept = settings;
    }

    [ReactiveCommand(CanExecute = nameof(_canSave))]
    private async Task SaveAsync()
    {
        Saved = false;
        var settings = new NaqelSettings
        {
            MaxActiveJobs = (int)(MaxActiveJobs ?? 0),
            ConnectionsPerJob = (int)(ConnectionsPerJob ?? 0),
            MaxBytesPerSecond = (long)(LimitKilobytes ?? 0) * 1000,
            DefaultDestination = DefaultDestination?.Uri,
            PluginSources = SourcesOf(PluginSources)
        };
        await _naqel.Settings.SetAsync(settings).ConfigureAwait(true);
        Kept = settings;
        Saved = true;
    }

    private static string[] SourcesOf(string sources) =>
        sources.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}
