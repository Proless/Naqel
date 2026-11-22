using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Naqel.Contracts;
using Naqel.Plugins;

namespace Naqel.Presentation;

/// <summary>
/// The queue: every job, the one selected with its details, and adding, pausing, resuming and removing jobs.
/// </summary>
public sealed partial class JobsViewModel : ViewModel
{
    private readonly INaqel _naqel;
    private readonly MainViewModel _main;

    internal JobsViewModel(INaqel naqel, MainViewModel main)
    {
        _naqel = naqel;
        _main = main;
    }

    /// <summary>Every job, in the order they were added.</summary>
    public ObservableCollection<JobViewModel> Jobs { get; } = [];

    /// <summary>The job whose details are shown, or <c>null</c>.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection))]
    [NotifyCanExecuteChangedFor(nameof(RemoveCommand), nameof(RemoveWithDataCommand))]
    public partial JobViewModel? Selected { get; set; }

    /// <summary>Whether a job is selected.</summary>
    public bool HasSelection => Selected != null;

    /// <summary>Adding links, while it's open, or <c>null</c>.</summary>
    [ObservableProperty]
    public partial AddLinksViewModel? AddLinks { get; private set; }

    /// <summary>How many jobs run now.</summary>
    [ObservableProperty]
    public partial int RunningCount { get; private set; }

    /// <summary>How fast all jobs together move, or empty.</summary>
    [ObservableProperty]
    public partial string TotalRateText { get; private set; } = "";

    internal void Load(IReadOnlyList<JobInfo> jobs)
    {
        var selected = Selected?.Id;
        Jobs.Clear();
        foreach (var job in jobs)
        {
            Jobs.Add(new JobViewModel(_naqel, job));
        }
        Selected = Jobs.FirstOrDefault(job => job.Id == selected);
        UpdateTotals();
    }

    internal void Apply(JobChanged changed)
    {
        var existing = Find(changed.Job.Id);
        if (changed.Kind == JobEventKind.Removed)
        {
            if (existing != null)
            {
                if (Selected == existing)
                {
                    Selected = null;
                }
                Jobs.Remove(existing);
            }
        }
        else if (existing == null)
        {
            Jobs.Add(new JobViewModel(_naqel, changed.Job));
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
        UpdateTotals();
    }

    internal void Apply(JobsProgressed progressed)
    {
        foreach (var progress in progressed.Jobs)
        {
            Find(progress.JobId)?.UpdateProgress(progress.Progress);
        }
        UpdateTotals();
    }

    /// <summary>Opens adding links, with <paramref name="links"/> already in it, such as links handed over.</summary>
    public void OpenAddLinks(string links = "")
    {
        AddLinks = new AddLinksViewModel(_naqel, _main, () => AddLinks = null) { Links = links };
        _ = AddLinks.LoadAsync();
    }

    [RelayCommand]
    private void Add() => OpenAddLinks();

    [RelayCommand]
    private Task PauseAllAsync() => RunAsync(async () =>
    {
        foreach (var job in Jobs.Where(job => job.CanPause).ToList())
        {
            await _naqel.Jobs.PauseAsync(job.Id).ConfigureAwait(true);
        }
    });

    [RelayCommand]
    private Task ResumeAllAsync() => RunAsync(async () =>
    {
        foreach (var job in Jobs.Where(job => job.State == JobState.Paused).ToList())
        {
            await _naqel.Jobs.ResumeAsync(job.Id).ConfigureAwait(true);
        }
    });

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private Task RemoveAsync() => RemoveAsync(deleteData: false);

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private async Task RemoveWithDataAsync()
    {
        if (Selected is { } job && await _main.ConfirmAsync("Remove and delete", $"Remove {job.Name} and delete what it transferred?").ConfigureAwait(true))
        {
            await RemoveAsync(deleteData: true).ConfigureAwait(true);
        }
    }

    [RelayCommand]
    private Task RemoveCompletedAsync() => RunAsync(async () =>
    {
        foreach (var job in Jobs.Where(job => job.State == JobState.Completed).ToList())
        {
            await _naqel.Jobs.RemoveAsync(job.Id).ConfigureAwait(true);
        }
    });

    private Task RemoveAsync(bool deleteData) => Selected is { } job
        ? RunAsync(() => _naqel.Jobs.RemoveAsync(job.Id, deleteData))
        : Task.CompletedTask;

    private JobViewModel? Find(string jobId) => Jobs.FirstOrDefault(job => job.Id == jobId);

    private void UpdateTotals()
    {
        RunningCount = Jobs.Count(job => job.IsRunning);
        TotalRateText = Format.Rate(Jobs.Where(job => job.State == JobState.Transferring).Sum(job => job.Rate));
    }
}

/// <summary>
/// Adding links: one or more, where they go, and labels for them.
/// </summary>
public sealed partial class AddLinksViewModel : ViewModel
{
    private readonly INaqel _naqel;
    private readonly MainViewModel _main;
    private readonly Action _close;

    internal AddLinksViewModel(INaqel naqel, MainViewModel main, Action close)
    {
        _naqel = naqel;
        _main = main;
        _close = close;
    }

    /// <summary>The links, one per line.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartCommand))]
    public partial string Links { get; set; } = "";

    /// <summary>The places the jobs can go: the storage locations, and a folder picked on this computer.</summary>
    public ObservableCollection<DestinationChoice> Destinations { get; } = [];

    /// <summary>Where the jobs go.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartCommand))]
    public partial DestinationChoice? Destination { get; set; }

    /// <summary>Whether a folder of this computer can be picked, as on the desktop's own Naqel.</summary>
    [ObservableProperty]
    public partial bool CanPickFolder { get; private set; }

    /// <summary>Labels for the jobs, separated by commas.</summary>
    [ObservableProperty]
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

    [RelayCommand]
    private async Task PickFolderAsync()
    {
        if (await _main.Services.PickFolderAsync("Save to").ConfigureAwait(true) is { } folder)
        {
            var choice = new DestinationChoice(folder, new Uri(Path.TrimEndingDirectorySeparator(folder) + Path.DirectorySeparatorChar));
            Destinations.Add(choice);
            Destination = choice;
        }
    }

    private bool CanStart => Destination != null && ParseLinks().Count > 0;

    [RelayCommand(CanExecute = nameof(CanStart))]
    private async Task StartAsync()
    {
        Problems.Clear();
        var labels = Labels.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var failed = new List<string>();
        await RunAsync(async () =>
        {
            foreach (var text in ParseLinks())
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
        }).ConfigureAwait(true);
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

    [RelayCommand]
    private void Cancel() => _close();

    private List<string> ParseLinks() =>
        [.. Links.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];
}

/// <summary>
/// A place jobs can go.
/// </summary>
/// <param name="Title">What to call it</param>
/// <param name="Uri">Its destination, such as <c>location://downloads/</c></param>
public sealed record DestinationChoice(string Title, Uri Uri);
