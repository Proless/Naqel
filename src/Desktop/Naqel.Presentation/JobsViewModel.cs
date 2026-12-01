using System.Collections.ObjectModel;
using System.Reactive.Linq;
using DynamicData;
using DynamicData.Binding;
using Naqel.Contracts;
using Naqel.Plugins;
using ReactiveUI.SourceGenerators;

namespace Naqel.Presentation;

/// <summary>
/// The queue: every job, those the filter lets through, the one selected with its details, and adding, pausing,
/// resuming and removing jobs. Every count, list and button follows the jobs as they change.
/// </summary>
public sealed partial class JobsViewModel : ViewModel, IDisposable
{
    private readonly INaqel _naqel;
    private readonly MainViewModel _main;
    private readonly SourceList<JobViewModel> _jobs = new();
    private readonly ReadOnlyObservableCollection<JobViewModel> _all;
    private readonly ReadOnlyObservableCollection<JobViewModel> _shown;
    private readonly IObservable<bool> _canPauseAll;
    private readonly IObservable<bool> _canResumeAll;
    private readonly IObservable<bool> _canRemoveCompleted;
    private readonly IObservable<bool> _hasSelection;

    internal JobsViewModel(INaqel naqel, MainViewModel main)
    {
        _naqel = naqel;
        _main = main;

        // Every job; the lists a view shows only take jobs added and removed, as a refresh would replace a job there
        // and lose the view's selection
        var jobs = _jobs.Connect();
        jobs.Bind(out _all).Subscribe();

        // The counts take each job again when its state or speed changes
        var snapshot = jobs.AutoRefresh(static job => job.State).AutoRefresh(static job => job.Rate)
            .QueryWhenChanged().StartWith([]).Replay(1).RefCount();

        // Those the filter lets through, again whenever a job's state changes; the selection goes when its job leaves
        var filter = this.WhenAnyValue(static x => x.Filter).Select(static filter => new Func<JobViewModel, bool>(job => filter.Matches(job.State)));
        jobs.AutoRefresh(static job => job.State).Filter(filter).WhereReasonsAreNot(ListChangeReason.Refresh).Bind(out _shown).Subscribe(_ =>
        {
            if (Selected != null && !_shown.Contains(Selected))
            {
                Selected = null;
            }
        });

        _titleHelper = this.WhenAnyValue(static x => x.Filter).Select(TitleOf).ToProperty(this, static x => x.Title);
        _runningCountHelper = snapshot.Select(static jobs => jobs.Count(static job => job.IsRunning)).ToProperty(this, static x => x.RunningCount);
        _totalRateTextHelper = snapshot
            .Select(static jobs => Format.Rate(jobs.Where(static job => job.State == JobState.Transferring).Sum(static job => job.Rate)))
            .ToProperty(this, static x => x.TotalRateText);
        _activeCountHelper = snapshot.Select(static jobs => jobs.Count(static job => JobFilter.Active.Matches(job.State))).ToProperty(this, static x => x.ActiveCount);
        _completedCountHelper = snapshot.Select(static jobs => jobs.Count(static job => JobFilter.Completed.Matches(job.State))).ToProperty(this, static x => x.CompletedCount);
        _failedCountHelper = snapshot.Select(static jobs => jobs.Count(static job => JobFilter.Failed.Matches(job.State))).ToProperty(this, static x => x.FailedCount);
        _countHelper = snapshot.Select(static jobs => jobs.Count).ToProperty(this, static x => x.Count);
        _isEmptyHelper = snapshot.Select(static jobs => jobs.Count == 0).ToProperty(this, static x => x.IsEmpty);
        _isFilteredEmptyHelper = snapshot.CombineLatest(this.WhenAnyValue(static x => x.Filter),
                static (jobs, filter) => jobs.Count > 0 && !jobs.Any(job => filter.Matches(job.State)))
            .ToProperty(this, static x => x.IsFilteredEmpty);
        _hasSelectionHelper = this.WhenAnyValue(static x => x.Selected).Select(static job => job != null).ToProperty(this, static x => x.HasSelection);

        // Each button only when it has something to do
        _canPauseAll = snapshot.Select(static jobs => jobs.Any(static job => job.CanPause)).DistinctUntilChanged();
        _canResumeAll = snapshot.Select(static jobs => jobs.Any(static job => job.State == JobState.Paused)).DistinctUntilChanged();
        _canRemoveCompleted = snapshot.Select(static jobs => jobs.Any(static job => job.State == JobState.Completed)).DistinctUntilChanged();
        _hasSelection = this.WhenAnyValue(static x => x.Selected).Select(static job => job != null);

        ShowErrorsOf(PauseAllCommand, ResumeAllCommand, RemoveCompletedCommand, RemoveCommand, RemoveWithDataCommand);
    }

    /// <summary>Every job, in the order they were added.</summary>
    public ReadOnlyObservableCollection<JobViewModel> Jobs => _all;

    /// <summary>The jobs <see cref="Filter"/> lets through, in the same order.</summary>
    public ReadOnlyObservableCollection<JobViewModel> Shown => _shown;

    /// <summary>Which jobs <see cref="Shown"/> has.</summary>
    [Reactive]
    public partial JobFilter Filter { get; set; }

    /// <summary>What the list is called, by its filter.</summary>
    [ObservableAsProperty]
    public partial string Title { get; }

    /// <summary>How many jobs there are.</summary>
    [ObservableAsProperty]
    public partial int Count { get; }

    /// <summary>Whether there are no jobs at all.</summary>
    [ObservableAsProperty]
    public partial bool IsEmpty { get; }

    /// <summary>Whether there are jobs, but none the filter lets through.</summary>
    [ObservableAsProperty]
    public partial bool IsFilteredEmpty { get; }

    /// <summary>How many jobs are still to finish.</summary>
    [ObservableAsProperty]
    public partial int ActiveCount { get; }

    /// <summary>How many jobs are done.</summary>
    [ObservableAsProperty]
    public partial int CompletedCount { get; }

    /// <summary>How many jobs failed.</summary>
    [ObservableAsProperty]
    public partial int FailedCount { get; }

    /// <summary>How many jobs run now.</summary>
    [ObservableAsProperty]
    public partial int RunningCount { get; }

    /// <summary>How fast all jobs together move, or empty.</summary>
    [ObservableAsProperty]
    public partial string TotalRateText { get; }

    /// <summary>The job whose details are shown, or <c>null</c>.</summary>
    [Reactive]
    public partial JobViewModel? Selected { get; set; }

    /// <summary>Whether a job is selected.</summary>
    [ObservableAsProperty]
    public partial bool HasSelection { get; }

    /// <summary>Adding links, while it's open, or <c>null</c>.</summary>
    [Reactive]
    public partial AddLinksViewModel? AddLinks { get; private set; }

    internal void Load(IReadOnlyList<JobInfo> jobs)
    {
        var selected = Selected?.Id;
        _jobs.Edit(list =>
        {
            list.Clear();
            list.AddRange(jobs.Select(job => new JobViewModel(_naqel, job)));
        });
        Selected = Find(selected);
    }

    internal void Apply(JobChanged changed)
    {
        var existing = Find(changed.Job.Id);
        if (changed.Kind == JobEventKind.Removed)
        {
            if (existing != null)
            {
                _jobs.Remove(existing);
            }
        }
        else if (existing == null)
        {
            _jobs.Add(new JobViewModel(_naqel, changed.Job));
        }
        else
        {
            existing.Update(changed.Job);
        }

        if (changed.Kind == JobEventKind.Completed)
        {
            _main.Services.Notify("Download complete", Find(changed.Job.Id)?.Name ?? changed.Job.Reference.ToString());
        }
        else if (changed.Kind == JobEventKind.Failed)
        {
            _main.Services.Notify("Download failed", $"{Find(changed.Job.Id)?.Name}: {changed.Job.Error?.Message}");
        }
    }

    internal void Apply(JobsProgressed progressed)
    {
        foreach (var progress in progressed.Jobs)
        {
            Find(progress.JobId)?.UpdateProgress(progress.Progress);
        }
    }

    /// <summary>Opens adding links, with <paramref name="links"/> already in it, such as links handed over.</summary>
    public void OpenAddLinks(string links = "")
    {
        AddLinks = new AddLinksViewModel(_naqel, _main, () => AddLinks = null) { Links = links };
        _ = AddLinks.LoadAsync();
    }

    [ReactiveCommand]
    private void Add() => OpenAddLinks();

    [ReactiveCommand(CanExecute = nameof(_canPauseAll))]
    private async Task PauseAllAsync()
    {
        foreach (var job in _all.Where(job => job.CanPause).ToList())
        {
            await _naqel.Jobs.PauseAsync(job.Id).ConfigureAwait(true);
        }
    }

    [ReactiveCommand(CanExecute = nameof(_canResumeAll))]
    private async Task ResumeAllAsync()
    {
        foreach (var job in _all.Where(job => job.State == JobState.Paused).ToList())
        {
            await _naqel.Jobs.ResumeAsync(job.Id).ConfigureAwait(true);
        }
    }

    [ReactiveCommand(CanExecute = nameof(_hasSelection))]
    private Task RemoveAsync() => Selected is { } job ? _naqel.Jobs.RemoveAsync(job.Id, deleteData: false) : Task.CompletedTask;

    [ReactiveCommand(CanExecute = nameof(_hasSelection))]
    private async Task RemoveWithDataAsync()
    {
        if (Selected is { } job && await _main.ConfirmAsync("Remove and delete", $"Remove {job.Name} and delete what it transferred?").ConfigureAwait(true))
        {
            await _naqel.Jobs.RemoveAsync(job.Id, deleteData: true).ConfigureAwait(true);
        }
    }

    [ReactiveCommand(CanExecute = nameof(_canRemoveCompleted))]
    private async Task RemoveCompletedAsync()
    {
        foreach (var job in _all.Where(job => job.State == JobState.Completed).ToList())
        {
            await _naqel.Jobs.RemoveAsync(job.Id).ConfigureAwait(true);
        }
    }

    /// <summary>Lets go of the jobs.</summary>
    public void Dispose() => _jobs.Dispose();

    private JobViewModel? Find(string? jobId) => jobId == null ? null : _all.FirstOrDefault(job => job.Id == jobId);

    private static string TitleOf(JobFilter filter) => filter switch
    {
        JobFilter.Active => "Active downloads",
        JobFilter.Completed => "Completed downloads",
        JobFilter.Failed => "Failed downloads",
        _ => "Downloads"
    };
}

/// <summary>
/// Adding links: one or more, where they go, and labels for them.
/// </summary>
public sealed partial class AddLinksViewModel : ViewModel
{
    private readonly INaqel _naqel;
    private readonly MainViewModel _main;
    private readonly Action _close;
    private readonly IObservable<bool> _canStart;
    private readonly IObservable<bool> _canPickFolder;

    internal AddLinksViewModel(INaqel naqel, MainViewModel main, Action close)
    {
        _naqel = naqel;
        _main = main;
        _close = close;

        // Something to add, and somewhere to put it
        _canStart = this.WhenAnyValue(static x => x.Links, static x => x.Destination)
            .Select(static values => values.Property2 != null && ParseLinks(values.Property1).Count > 0);
        _canPickFolder = this.WhenAnyValue(static x => x.CanPickFolder);
        ShowErrorsOf(StartCommand, PickFolderCommand);
    }

    /// <summary>The links, one per line.</summary>
    [Reactive]
    public partial string Links { get; set; } = "";

    /// <summary>The places the jobs can go: the storage locations, and a folder picked on this computer.</summary>
    public ObservableCollection<DestinationChoice> Destinations { get; } = [];

    /// <summary>Where the jobs go.</summary>
    [Reactive]
    public partial DestinationChoice? Destination { get; set; }

    /// <summary>Whether a folder of this computer can be picked, as on the desktop's own Naqel.</summary>
    [Reactive]
    public partial bool CanPickFolder { get; private set; }

    /// <summary>Labels for the jobs, separated by commas.</summary>
    [Reactive]
    public partial string Labels { get; set; } = "";

    /// <summary>The links that couldn't be added, and why.</summary>
    public ObservableCollection<string> Problems { get; } = [];

    internal async Task LoadAsync()
    {
        var info = _main.Info;
        CanPickFolder = info?.LocalFiles == true;
        var settings = await _naqel.Settings.GetAsync().ConfigureAwait(true);
        var locations = await _naqel.Locations.ListAsync().ConfigureAwait(true);
        Destinations.Clear();
        foreach (var location in locations.Where(location => location.Available))
        {
            Destinations.Add(new DestinationChoice(location.Name, location.Uri));
        }
        Destination = Destinations.FirstOrDefault(choice => choice.Uri == settings.DefaultDestination) ?? Destinations.FirstOrDefault();
    }

    [ReactiveCommand(CanExecute = nameof(_canPickFolder))]
    private async Task PickFolderAsync()
    {
        if (await _main.Services.PickFolderAsync("Save to").ConfigureAwait(true) is { } folder)
        {
            var choice = new DestinationChoice(folder, new Uri(Path.TrimEndingDirectorySeparator(folder) + Path.DirectorySeparatorChar));
            Destinations.Add(choice);
            Destination = choice;
        }
    }

    [ReactiveCommand(CanExecute = nameof(_canStart))]
    private async Task StartAsync()
    {
        Problems.Clear();
        var labels = Labels.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var failed = new List<string>();
        foreach (var text in ParseLinks(Links))
        {
            if (!Uri.TryCreate(text, UriKind.Absolute, out var link))
            {
                Problems.Add($"{text}: not a link");
                failed.Add(text);
                continue;
            }
            try
            {
                await _naqel.Jobs.AddAsync(new AddJobRequest(link) { Destination = Destination!.Uri, Labels = labels }).ConfigureAwait(true);
            }
            catch (NaqelException ex)
            {
                Problems.Add($"{text}: {ex.Message}");
                failed.Add(text);
            }
        }
        if (failed.Count == 0)
        {
            _close();
        }
        else
        {
            // What failed stays, to be fixed and tried again
            Links = string.Join(Environment.NewLine, failed);
        }
    }

    [ReactiveCommand]
    private void Cancel() => _close();

    private static List<string> ParseLinks(string links) =>
        [.. links.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];
}

/// <summary>
/// A place jobs can go.
/// </summary>
/// <param name="Title">What to call it</param>
/// <param name="Uri">Its destination, such as <c>location://downloads/</c></param>
public sealed record DestinationChoice(string Title, Uri Uri);
