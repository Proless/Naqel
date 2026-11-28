using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Naqel.Contracts;
using Naqel.Storage;

namespace Naqel.Presentation;

/// <summary>
/// The storage locations, and adding one of any kind a plugin offers, with the settings that kind needs.
/// </summary>
public sealed partial class LocationsViewModel : ViewModel
{
    private const string FolderKind = "folder";

    private readonly INaqel _naqel;
    private readonly MainViewModel _main;

    internal LocationsViewModel(INaqel naqel, MainViewModel main)
    {
        _naqel = naqel;
        _main = main;
    }

    /// <summary>The storage locations.</summary>
    public ObservableCollection<LocationInfo> Locations { get; } = [];

    /// <summary>The kinds of storage a location can be.</summary>
    public ObservableCollection<StorageKindInfo> Kinds { get; } = [];

    /// <summary>The location selected, or <c>null</c>.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RemoveCommand))]
    public partial LocationInfo? Selected { get; set; }

    /// <summary>The new location's name.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddCommand))]
    public partial string NewName { get; set; } = "";

    /// <summary>The new location's kind.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddCommand))]
    public partial StorageKindInfo? NewKind { get; set; }

    /// <summary>What happens when a file is already there.</summary>
    [ObservableProperty]
    public partial WriteMode NewMode { get; set; } = WriteMode.Overwrite;

    /// <summary>The choices for <see cref="NewMode"/>.</summary>
    public IReadOnlyList<WriteMode> Modes { get; } = Enum.GetValues<WriteMode>();

    /// <summary>The settings the new location's kind needs.</summary>
    public ObservableCollection<SettingEditorViewModel> NewSettings { get; } = [];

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

    // A folder's path can be picked, where this Naqel saves to this computer's folders
    partial void OnNewKindChanged(StorageKindInfo? value)
    {
        NewSettings.Clear();
        if (value == null)
        {
            return;
        }
        var browse = value.Kind == FolderKind && _main.Info?.LocalFiles == true ? _main.Services : null;
        foreach (var definition in value.Settings)
        {
            NewSettings.Add(new SettingEditorViewModel(definition, value: null, browse: definition.Key == "path" ? browse : null));
        }
    }

    private bool CanAdd => NewName.Length > 0 && NewKind != null;

    [RelayCommand(CanExecute = nameof(CanAdd))]
    private async Task AddAsync()
    {
        var settings = NewSettings.Where(setting => setting.Result != null).ToDictionary(setting => setting.Definition.Key, setting => setting.Result!);
        if (await TryRunAsync(() => _naqel.Locations.AddAsync(new AddLocationRequest(NewName.Trim(), NewKind!.Kind) { Mode = NewMode, Settings = settings })).ConfigureAwait(true))
        {
            NewName = "";
            OnNewKindChanged(NewKind);
        }
    }

    private bool CanRemove => Selected != null;

    [RelayCommand(CanExecute = nameof(CanRemove))]
    private async Task RemoveAsync()
    {
        if (Selected is { } location && await _main.ConfirmAsync("Remove location", $"Remove {location.Name}? Jobs that save to it fail when they next need it; its files stay.").ConfigureAwait(true))
        {
            await RunAsync(() => _naqel.Locations.RemoveAsync(location.Name)).ConfigureAwait(true);
        }
    }
}

/// <summary>
/// The plugins: those loaded, failed or waiting for a restart, the catalog, and each plugin's settings.
/// </summary>
public sealed partial class PluginsViewModel : ViewModel
{
    private readonly INaqel _naqel;

    internal PluginsViewModel(INaqel naqel)
    {
        _naqel = naqel;
    }

    /// <summary>The plugins, without those built into Naqel.</summary>
    public ObservableCollection<PluginInfo> Plugins { get; } = [];

    /// <summary>Whether a plugin is installed or removed on the next start.</summary>
    [ObservableProperty]
    public partial bool RestartNeeded { get; private set; }

    /// <summary>The plugin selected, or <c>null</c>.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RemoveCommand), nameof(SaveSettingsCommand))]
    public partial PluginInfo? Selected { get; set; }

    /// <summary>The selected plugin's settings.</summary>
    public ObservableCollection<SettingEditorViewModel> Settings { get; } = [];

    /// <summary>What to search the catalog for.</summary>
    [ObservableProperty]
    public partial string Query { get; set; } = "";

    /// <summary>What the catalog found.</summary>
    public ObservableCollection<PluginPackage> Found { get; } = [];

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
    }

    partial void OnSelectedChanged(PluginInfo? value) => _ = LoadSettingsAsync(value);

    private async Task LoadSettingsAsync(PluginInfo? plugin)
    {
        Settings.Clear();
        if (plugin is not { Status: PluginStatus.Loaded })
        {
            return;
        }
        await RunAsync(async () =>
        {
            var values = await _naqel.Plugins.GetSettingsAsync(plugin.Id).ConfigureAwait(true);
            if (Selected?.Id == plugin.Id)
            {
                foreach (var value in values)
                {
                    Settings.Add(new SettingEditorViewModel(value.Definition, value.Value, value.IsSet));
                }
            }
        }).ConfigureAwait(true);
    }

    private bool HasLoadedSelection => Selected is { Status: PluginStatus.Loaded };

    [RelayCommand(CanExecute = nameof(HasLoadedSelection))]
    private Task SaveSettingsAsync() => Selected is { } plugin
        ? RunAsync(async () =>
        {
            foreach (var setting in Settings.Where(setting => setting.IsChanged).ToList())
            {
                await _naqel.Plugins.SetSettingAsync(plugin.Id, setting.Definition.Key, setting.Result).ConfigureAwait(true);
            }
            await LoadSettingsAsync(plugin).ConfigureAwait(true);
        })
        : Task.CompletedTask;

    [RelayCommand]
    private Task SearchAsync() => RunAsync(async () =>
    {
        var found = await _naqel.Plugins.SearchAsync(Query.Trim()).ConfigureAwait(true);
        Found.Clear();
        foreach (var package in found)
        {
            Found.Add(package);
        }
    });

    [RelayCommand]
    private Task InstallAsync(PluginPackage? package) => package == null
        ? Task.CompletedTask
        : RunAsync(() => _naqel.Plugins.InstallAsync(package.Id, package.Version));

    private bool CanRemove => Selected is { PendingRemoval: false };

    [RelayCommand(CanExecute = nameof(CanRemove))]
    private Task RemoveAsync() => Selected is { } plugin ? RunAsync(() => _naqel.Plugins.RemoveAsync(plugin.Id)) : Task.CompletedTask;
}

/// <summary>
/// The accounts, and signing in to and out of the services plugins offer.
/// </summary>
public sealed partial class AccountsViewModel : ViewModel
{
    private readonly INaqel _naqel;

    internal AccountsViewModel(INaqel naqel)
    {
        _naqel = naqel;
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
    [RelayCommand]
    private Task SignInAsync(ServiceInfo? service) => service == null ? Task.CompletedTask : RunAsync(() => _naqel.Accounts.SignInAsync(service.Service));

    [RelayCommand]
    private Task SignOutAsync(Plugins.AccountInfo? account) => account == null ? Task.CompletedTask : RunAsync(() => _naqel.Accounts.SignOutAsync(account.Service, account.Id));
}

/// <summary>
/// Naqel's own settings, as typed until they're saved.
/// </summary>
public sealed partial class SettingsViewModel : ViewModel
{
    private readonly INaqel _naqel;

    internal SettingsViewModel(INaqel naqel)
    {
        _naqel = naqel;
    }

    /// <summary>How many jobs may run at once.</summary>
    [ObservableProperty]
    public partial decimal? MaxActiveJobs { get; set; }

    /// <summary>How many connections a new job uses.</summary>
    [ObservableProperty]
    public partial decimal? ConnectionsPerJob { get; set; }

    /// <summary>The speed limit for all jobs together, in KB/s; 0 for none.</summary>
    [ObservableProperty]
    public partial decimal? LimitKilobytes { get; set; }

    /// <summary>The places jobs can go by default.</summary>
    public ObservableCollection<DestinationChoice> Destinations { get; } = [];

    /// <summary>Where jobs go when none is chosen, or <c>null</c>.</summary>
    [ObservableProperty]
    public partial DestinationChoice? DefaultDestination { get; set; }

    /// <summary>The catalog's sources, one per line.</summary>
    [ObservableProperty]
    public partial string PluginSources { get; set; } = "";

    /// <summary>The desktop app's own options, or <c>null</c> where there are none.</summary>
    public DesktopOptionsViewModel? Desktop { get; init; }

    /// <summary>Whether the last save worked, to say so.</summary>
    [ObservableProperty]
    public partial bool Saved { get; private set; }

    internal async Task LoadAsync()
    {
        Apply(await _naqel.Settings.GetAsync().ConfigureAwait(true), await _naqel.Locations.ListAsync().ConfigureAwait(true));
    }

    internal void Apply(NaqelSettings settings, IReadOnlyList<LocationInfo>? locations = null)
    {
        MaxActiveJobs = settings.MaxActiveJobs;
        ConnectionsPerJob = settings.ConnectionsPerJob;
        LimitKilobytes = settings.MaxBytesPerSecond / 1024;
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
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        Saved = false;
        var settings = new NaqelSettings
        {
            MaxActiveJobs = (int)(MaxActiveJobs ?? 0),
            ConnectionsPerJob = (int)(ConnectionsPerJob ?? 0),
            MaxBytesPerSecond = (long)(LimitKilobytes ?? 0) * 1024,
            DefaultDestination = DefaultDestination?.Uri,
            PluginSources = PluginSources.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        };
        Saved = await TryRunAsync(() => _naqel.Settings.SetAsync(settings)).ConfigureAwait(true);
    }
}
