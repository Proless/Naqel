using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Naqel.Contracts;

namespace Naqel.Presentation;

/// <summary>
/// The desktop app's window: its sections, the questions waiting, and the events that keep everything current. It
/// uses only <see cref="INaqel"/>, so it shows this computer's Naqel or a server's the same way.
/// </summary>
public sealed partial class MainViewModel : ViewModel, IAsyncDisposable
{
    private readonly INaqel _naqel;
    private readonly CancellationTokenSource _stopping = new();
    private Task? _events;

    /// <summary>
    /// A window onto <paramref name="naqel"/>, on the desktop <paramref name="services"/> provides, with the desktop's
    /// own options when <paramref name="integration"/> is given.
    /// </summary>
    public MainViewModel(INaqel naqel, IDesktopServices services, IDesktopIntegration? integration = null)
    {
        _naqel = naqel ?? throw new ArgumentNullException(nameof(naqel));
        Services = services ?? throw new ArgumentNullException(nameof(services));
        Jobs = new JobsViewModel(naqel, this);
        Locations = new LocationsViewModel(naqel, this);
        Plugins = new PluginsViewModel(naqel);
        Accounts = new AccountsViewModel(naqel);
        Settings = new SettingsViewModel(naqel) { Desktop = integration == null ? null : new DesktopOptionsViewModel(integration) };
        Sections = [new("Downloads", Jobs), new("Locations", Locations), new("Plugins", Plugins), new("Accounts", Accounts), new("Settings", Settings)];
        Section = Sections[0];
    }

    /// <summary>The desktop the window is on.</summary>
    public IDesktopServices Services { get; }

    /// <summary>Which Naqel this is, once started.</summary>
    [ObservableProperty]
    public partial NaqelInfo? Info { get; private set; }

    /// <summary>The queue.</summary>
    public JobsViewModel Jobs { get; }

    /// <summary>The storage locations.</summary>
    public LocationsViewModel Locations { get; }

    /// <summary>The plugins.</summary>
    public PluginsViewModel Plugins { get; }

    /// <summary>The accounts.</summary>
    public AccountsViewModel Accounts { get; }

    /// <summary>Naqel's settings.</summary>
    public SettingsViewModel Settings { get; }

    /// <summary>The sections the window shows one of.</summary>
    public IReadOnlyList<Section> Sections { get; }

    /// <summary>The section shown.</summary>
    [ObservableProperty]
    public partial Section Section { get; set; }

    /// <summary>The questions waiting for the user's answer; the dialog asks the first.</summary>
    public ObservableCollection<QuestionViewModel> Questions { get; } = [];

    /// <summary>The question the dialog asks now, or <c>null</c>.</summary>
    public QuestionViewModel? Question => Questions.FirstOrDefault();

    /// <summary>A confirmation the window asks now, or <c>null</c>.</summary>
    [ObservableProperty]
    public partial ConfirmationViewModel? Confirmation { get; private set; }

    /// <summary>
    /// Loads everything to show, and keeps it current from then on.
    /// </summary>
    public async Task StartAsync()
    {
        // Subscribed before loading, so nothing that happens meanwhile is missed
        var events = _naqel.SubscribeAsync(_stopping.Token);
        await LoadAsync().ConfigureAwait(true);
        _events = Task.Run(() => FollowAsync(events));
    }

    /// <summary>
    /// Asks the user to confirm something, in the window.
    /// </summary>
    public async Task<bool> ConfirmAsync(string title, string message)
    {
        var confirmation = new ConfirmationViewModel(title, message);
        Confirmation = confirmation;
        try
        {
            return await confirmation.Answer.ConfigureAwait(true);
        }
        finally
        {
            if (Confirmation == confirmation)
            {
                Confirmation = null;
            }
        }
    }

    /// <summary>
    /// Opens adding links with <paramref name="links"/>, such as links handed over by the browser or the system.
    /// </summary>
    public void AddLinks(IEnumerable<string> links)
    {
        Section = Sections[0];
        Jobs.OpenAddLinks(string.Join(Environment.NewLine, links));
    }

    /// <summary>
    /// Stops following the events.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        await _stopping.CancelAsync().ConfigureAwait(false);
        if (_events != null)
        {
            await _events.ConfigureAwait(false);
        }
        _stopping.Dispose();
    }

    [RelayCommand]
    private void Show(Section section) => Section = section;

    private async Task LoadAsync()
    {
        await RunAsync(async () =>
        {
            Info = await _naqel.GetInfoAsync().ConfigureAwait(true);
            var jobs = await _naqel.Jobs.ListAsync().ConfigureAwait(true);
            var questions = await _naqel.Interactions.ListAsync().ConfigureAwait(true);
            Jobs.Load(jobs);
            Questions.Clear();
            foreach (var question in questions)
            {
                Questions.Add(Ask(question));
            }
            OnPropertyChanged(nameof(Question));
            await Locations.LoadAsync().ConfigureAwait(true);
            await Plugins.LoadAsync().ConfigureAwait(true);
            await Accounts.LoadAsync().ConfigureAwait(true);
            await Settings.LoadAsync().ConfigureAwait(true);
        }).ConfigureAwait(true);
    }

    // Each event changes the view models on the UI thread; after falling behind, everything is listed again
    private async Task FollowAsync(IAsyncEnumerable<NaqelEvent> events)
    {
        while (!_stopping.IsCancellationRequested)
        {
            try
            {
                await foreach (var naqelEvent in events.ConfigureAwait(false))
                {
                    Services.Post(() => Apply(naqelEvent));
                }
                return;
            }
            catch (OperationCanceledException) when (_stopping.IsCancellationRequested)
            {
                return;
            }
            catch (NaqelException ex) when (ex.Code == NaqelErrorCode.FellBehind)
            {
                events = _naqel.SubscribeAsync(_stopping.Token);
                var loaded = new TaskCompletionSource();
                Services.Post(async () =>
                {
                    await LoadAsync().ConfigureAwait(true);
                    loaded.TrySetResult();
                });
                await loaded.Task.ConfigureAwait(false);
            }
        }
    }

    internal void Apply(NaqelEvent naqelEvent)
    {
        switch (naqelEvent)
        {
            case JobChanged changed:
                Jobs.Apply(changed);
                break;
            case JobsProgressed progressed:
                Jobs.Apply(progressed);
                break;
            case InteractionAsked asked when Questions.All(question => question.Id != asked.Interaction.Id):
                Questions.Add(Ask(asked.Interaction));
                OnPropertyChanged(nameof(Question));
                Services.Notify("Naqel needs an answer", asked.Interaction.Request.Title);
                break;
            case InteractionEnded ended:
                if (Questions.FirstOrDefault(question => question.Id == ended.InteractionId) is { } done)
                {
                    Questions.Remove(done);
                    OnPropertyChanged(nameof(Question));
                }
                break;
            case LocationsChanged:
                _ = ReloadAsync(Locations.LoadAsync);
                _ = ReloadAsync(Settings.LoadAsync);
                break;
            case AccountsChanged:
                _ = ReloadAsync(Accounts.LoadAsync);
                break;
            case PluginsChanged:
                _ = ReloadAsync(Plugins.LoadAsync);
                break;
            case SettingsChanged settings:
                Settings.Apply(settings.Settings);
                break;
        }
    }

    // A section that can't be listed again says so, and the rest goes on
    private async Task ReloadAsync(Func<Task> load)
    {
        try
        {
            await load().ConfigureAwait(true);
        }
        catch (NaqelException ex)
        {
            Error = ex.Message;
        }
    }

    private QuestionViewModel Ask(InteractionInfo question) =>
        new(_naqel, Services, question, question.Request.JobId is { } jobId ? Jobs.Jobs.FirstOrDefault(job => job.Id == jobId)?.Name : null);
}

/// <summary>
/// A section of the window, such as the downloads or the settings.
/// </summary>
/// <param name="Title">What it's called</param>
/// <param name="Content">Its view model</param>
public sealed record Section(string Title, ViewModel Content);
