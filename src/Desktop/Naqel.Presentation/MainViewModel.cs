using System.Collections.ObjectModel;
using System.Globalization;
using System.Reactive.Linq;
using DynamicData;
using Naqel.Contracts;
using ReactiveUI.SourceGenerators;

namespace Naqel.Presentation;

/// <summary>
/// The desktop app's window: its sections, the questions waiting, and the events that keep everything current. It
/// uses only <see cref="INaqel"/>, so it shows this computer's Naqel or a server's the same way.
/// </summary>
public sealed partial class MainViewModel : ViewModel, IAsyncDisposable
{
    private readonly INaqel _naqel;
    private readonly CancellationTokenSource _stopping = new();
    private readonly NavigationItem _allDownloads;
    private readonly SourceList<QuestionViewModel> _questions = new();
    private readonly ReadOnlyObservableCollection<QuestionViewModel> _questionsView;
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
        _allDownloads = new NavigationItem("All", "all", Sections[0], JobFilter.All);
        Navigation =
        [
            new NavigationItem("Downloads", "downloads")
            {
                Children =
                [
                    _allDownloads,
                    new NavigationItem("Active", "active", Sections[0], JobFilter.Active),
                    new NavigationItem("Completed", "completed", Sections[0], JobFilter.Completed),
                    new NavigationItem("Failed", "failed", Sections[0], JobFilter.Failed)
                ]
            },
            new NavigationItem("Manage", "manage")
            {
                Children =
                [
                    new NavigationItem("Locations", "locations", Sections[1]),
                    new NavigationItem("Plugins", "plugins", Sections[2]),
                    new NavigationItem("Accounts", "accounts", Sections[3])
                ]
            },
            new NavigationItem("Settings", "settings", Sections[4])
        ];
        Section = Sections[0];
        SelectedNavigation = _allDownloads;

        // The side bar's entry picks the section, and for the downloads, which of them; a section shown otherwise,
        // such as for links handed over, picks its entry
        this.WhenAnyValue(static x => x.SelectedNavigation).Subscribe(item =>
        {
            if (item?.Section is { } section)
            {
                if (item.Filter is { } filter)
                {
                    Jobs.Filter = filter;
                }
                Section = section;
            }
        });
        this.WhenAnyValue(static x => x.Section).Subscribe(section =>
        {
            if (SelectedNavigation?.Section != section)
            {
                SelectedNavigation = Navigation.SelectMany(item => item.Children.Prepend(item)).FirstOrDefault(item => item.Section == section);
            }
        });

        // How many downloads each list has, beside it
        var counts = Navigation[0].Children.ToDictionary(item => item.Filter!.Value);
        Jobs.WhenAnyValue(static x => x.Count, static x => x.ActiveCount, static x => x.CompletedCount, static x => x.FailedCount).Subscribe(values =>
        {
            counts[JobFilter.All].Badge = BadgeOf(values.Property1);
            counts[JobFilter.Active].Badge = BadgeOf(values.Property2);
            counts[JobFilter.Completed].Badge = BadgeOf(values.Property3);
            counts[JobFilter.Failed].Badge = BadgeOf(values.Property4);
        });

        // The dialog asks the first question waiting
        _questions.Connect().Bind(out _questionsView).Subscribe();
        _questionHelper = _questions.Connect().QueryWhenChanged(static questions => questions.FirstOrDefault()).StartWith((QuestionViewModel?)null)
            .ToProperty(this, static x => x.Question);
    }

    /// <summary>The side bar's entries, some of them groups that fold open.</summary>
    public IReadOnlyList<NavigationItem> Navigation { get; }

    /// <summary>The side bar's entry shown, which picks the section and, for downloads, the filter.</summary>
    [Reactive]
    public partial NavigationItem? SelectedNavigation { get; set; }

    /// <summary>The desktop the window is on.</summary>
    public IDesktopServices Services { get; }

    /// <summary>Which Naqel this is, once started.</summary>
    [Reactive]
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
    [Reactive]
    public partial Section Section { get; set; }

    /// <summary>The questions waiting for the user's answer; the dialog asks the first.</summary>
    public ReadOnlyObservableCollection<QuestionViewModel> Questions => _questionsView;

    /// <summary>The question the dialog asks now, or <c>null</c>.</summary>
    [ObservableAsProperty]
    public partial QuestionViewModel? Question { get; }

    /// <summary>A confirmation the window asks now, or <c>null</c>.</summary>
    [Reactive]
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
        // Every download, so the new ones show
        SelectedNavigation = _allDownloads;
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
        _questions.Dispose();
        Jobs.Dispose();
        Locations.Dispose();
        Plugins.Dispose();
    }

    private async Task LoadAsync()
    {
        try
        {
            Error = null;
            Info = await _naqel.GetInfoAsync().ConfigureAwait(true);
            var jobs = await _naqel.Jobs.ListAsync().ConfigureAwait(true);
            var questions = await _naqel.Interactions.ListAsync().ConfigureAwait(true);
            Jobs.Load(jobs);
            _questions.Edit(list =>
            {
                list.Clear();
                list.AddRange(questions.Select(Ask));
            });
            await Locations.LoadAsync().ConfigureAwait(true);
            await Plugins.LoadAsync().ConfigureAwait(true);
            await Accounts.LoadAsync().ConfigureAwait(true);
            await Settings.LoadAsync().ConfigureAwait(true);
        }
        catch (NaqelException ex)
        {
            Error = ex.Message;
        }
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
                // A question asked before its job was listed names it now
                foreach (var question in _questionsView.Where(question => question.JobName == null && question.Question.Request.JobId == changed.Job.Id))
                {
                    question.JobName = Jobs.Jobs.FirstOrDefault(job => job.Id == changed.Job.Id)?.Name;
                }
                break;
            case JobsProgressed progressed:
                Jobs.Apply(progressed);
                break;
            case InteractionAsked asked when _questionsView.All(question => question.Id != asked.Interaction.Id):
                _questions.Add(Ask(asked.Interaction));
                Services.Notify("Naqel needs an answer", asked.Interaction.Request.Title);
                break;
            case InteractionEnded ended:
                if (_questionsView.FirstOrDefault(question => question.Id == ended.InteractionId) is { } done)
                {
                    _questions.Remove(done);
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

    private static string? BadgeOf(int count) => count > 0 ? count.ToString(CultureInfo.CurrentCulture) : null;
}

/// <summary>
/// A section of the window, such as the downloads or the settings.
/// </summary>
/// <param name="Title">What it's called</param>
/// <param name="Content">Its view model</param>
public sealed record Section(string Title, ViewModel Content);
