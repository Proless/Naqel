using System.Collections.ObjectModel;
using System.Globalization;
using System.Reactive.Linq;
using Naqel.Contracts;
using Naqel.Plugins;
using ReactiveUI.Reactive;
using ReactiveUI.SourceGenerators;

namespace Naqel.Presentation;

/// <summary>
/// A job in the queue: what it is, how far it got, its files and their parts, and what can be done with it.
/// </summary>
public sealed partial class JobViewModel : ViewModel
{
    private readonly INaqel _naqel;
    private readonly IObservable<bool> _canPause;
    private readonly IObservable<bool> _canResume;
    private readonly IObservable<bool> _canApplyLimits;

    /// <summary>
    /// A view of <paramref name="job"/>.
    /// </summary>
    public JobViewModel(INaqel naqel, JobInfo job)
    {
        _naqel = naqel ?? throw new ArgumentNullException(nameof(naqel));
        ArgumentNullException.ThrowIfNull(job);
        Id = job.Id;
        Job = job;
        LimitText = KilobytesText(job.Limits);
        ConnectionsText = ConnectionsTextOf(job.Limits);
        Update(job);

        // Both follow the state, which raises their notifications too
        _canPause = this.WhenAnyValue(static x => x.CanPause);
        _canResume = this.WhenAnyValue(static x => x.CanResume);

        // The limits as typed: why they can't be applied, or whether they differ from the job's own
        var typed = this.WhenAnyValue(static x => x.LimitText, static x => x.ConnectionsText, static x => x.Job)
            .Select(static values => (Parsed: ParseLimits(values.Property1, values.Property2), values.Property3.Limits));
        _limitsProblemHelper = typed.Select(static typed => typed.Parsed.Problem).ToProperty(this, static x => x.LimitsProblem);
        _canApplyLimits = typed.Select(static typed => typed.Parsed.Limits is { } limits && limits != typed.Limits);

        ShowErrorsOf(PauseCommand, ResumeCommand, ApplyLimitsCommand);
    }

    /// <summary>The job's id.</summary>
    public string Id { get; }

    /// <summary>The job as it was last reported.</summary>
    [Reactive(nameof(Rate))]
    public partial JobInfo Job { get; private set; }

    /// <summary>What to call it: its file's name, or the last part of its link.</summary>
    [Reactive]
    public partial string Name { get; private set; } = "";

    /// <summary>Its state.</summary>
    [Reactive(nameof(StateText), nameof(CanPause), nameof(CanResume), nameof(IsRunning))]
    public partial JobState State { get; private set; }

    /// <summary>How far it got, from 0 to 1.</summary>
    [Reactive]
    public partial double Fraction { get; private set; }

    /// <summary>Whether its whole size isn't known yet, so its progress can't be shown as a fraction.</summary>
    [Reactive]
    public partial bool IsSizeUnknown { get; private set; }

    /// <summary>How much moved, such as 12 MB of 40 MB.</summary>
    [Reactive]
    public partial string SizeText { get; private set; } = "";

    /// <summary>How fast it moves, or empty.</summary>
    [Reactive]
    public partial string RateText { get; private set; } = "";

    /// <summary>How long is left, or empty.</summary>
    [Reactive]
    public partial string RemainingText { get; private set; } = "";

    /// <summary>Why it failed, or <c>null</c>.</summary>
    [Reactive]
    public partial string? ErrorText { get; private set; }

    /// <summary>How fast it moves, in bytes per second.</summary>
    public double Rate => Job.Progress.Rate;

    /// <summary>Its files, with their parts.</summary>
    public ObservableCollection<FileViewModel> Files { get; } = [];

    /// <summary>
    /// The job's own speed limit, in KB/s, as typed; empty or 0 for none. What's typed stays while the job reports
    /// on, until it's applied.
    /// </summary>
    [Reactive]
    public partial string LimitText { get; set; } = "";

    /// <summary>The most connections the job may use, as typed; empty for Naqel's default.</summary>
    [Reactive]
    public partial string ConnectionsText { get; set; } = "";

    /// <summary>Why the limits as typed can't be applied, or <c>null</c>.</summary>
    [ObservableAsProperty]
    public partial string? LimitsProblem { get; }

    /// <summary>Its state, as the UI says it.</summary>
    public string StateText => State switch
    {
        JobState.NeedsAttention => "Needs attention",
        JobState.Transferring => "Transferring",
        _ => State.ToString()
    };

    /// <summary>Whether it's moving bytes, or about to.</summary>
    public bool IsRunning => State is JobState.Preparing or JobState.Checking or JobState.Transferring or JobState.NeedsAttention;

    /// <summary>Whether it can be paused now.</summary>
    public bool CanPause => State is not (JobState.Paused or JobState.Completed or JobState.Seeding or JobState.Failed or JobState.Finishing);

    /// <summary>Whether it can be resumed or tried again now.</summary>
    public bool CanResume => State is JobState.Paused or JobState.Failed;

    /// <summary>
    /// Takes in the job as it's now.
    /// </summary>
    public void Update(JobInfo job)
    {
        ArgumentNullException.ThrowIfNull(job);
        // Limits typed but not applied stay; those that show the job's limits follow them
        if (LimitText == KilobytesText(Job.Limits) && ConnectionsText == ConnectionsTextOf(Job.Limits))
        {
            LimitText = KilobytesText(job.Limits);
            ConnectionsText = ConnectionsTextOf(job.Limits);
        }
        Job = job;
        State = job.State;
        ErrorText = job.Error is { } error ? $"{error.Message} ({error.Kind})" : null;
        UpdateProgress(job.Progress);
    }

    /// <summary>
    /// Takes in how far the job got now.
    /// </summary>
    public void UpdateProgress(JobSnapshot progress)
    {
        ArgumentNullException.ThrowIfNull(progress);
        Job = Job with { Progress = progress };
        Name = progress.Files is [var file] ? file.Name : NameOf(Job.Reference);
        Fraction = State is JobState.Completed or JobState.Seeding ? 1 : Format.Fraction(progress.Transferred, progress.Total);
        IsSizeUnknown = progress.Total == null && IsRunning;
        SizeText = progress.Total is long total
            ? $"{Format.Bytes(progress.Transferred)} of {Format.Bytes(total)}"
            : Format.Bytes(progress.Transferred);
        RateText = State == JobState.Transferring ? Format.Rate(progress.Rate) : "";
        RemainingText = State == JobState.Transferring ? Format.Remaining(progress.Transferred, progress.Total, progress.Rate) : "";

        // The files keep their view models, so a UI that shows them doesn't start over on every report
        for (var i = 0; i < progress.Files.Count; i++)
        {
            if (i < Files.Count && Files[i].Path == progress.Files[i].Path)
            {
                Files[i].Update(progress.Files[i]);
            }
            else if (i < Files.Count)
            {
                Files[i] = new FileViewModel(progress.Files[i]);
            }
            else
            {
                Files.Add(new FileViewModel(progress.Files[i]));
            }
        }
        while (Files.Count > progress.Files.Count)
        {
            Files.RemoveAt(Files.Count - 1);
        }
    }

    [ReactiveCommand(CanExecute = nameof(_canPause))]
    private Task PauseAsync() => _naqel.Jobs.PauseAsync(Id);

    [ReactiveCommand(CanExecute = nameof(_canResume))]
    private Task ResumeAsync() => _naqel.Jobs.ResumeAsync(Id);

    [ReactiveCommand(CanExecute = nameof(_canApplyLimits))]
    private async Task ApplyLimitsAsync()
    {
        if (ParseLimits(LimitText, ConnectionsText).Limits is { } limits)
        {
            await _naqel.Jobs.SetLimitsAsync(Id, limits).ConfigureAwait(true);
            Job = Job with { Limits = limits };
        }
    }

    // The limits as typed, or why they aren't limits
    private static (JobLimits? Limits, string? Problem) ParseLimits(string limitText, string connectionsText)
    {
        long kilobytes = 0;
        int connections = 0;
        if ((limitText.Length > 0 && !long.TryParse(limitText, NumberStyles.Integer, CultureInfo.CurrentCulture, out kilobytes)) || kilobytes < 0 || kilobytes > long.MaxValue / 1024)
        {
            return (null, "The speed limit is a number of KB/s");
        }
        if ((connectionsText.Length > 0 && !int.TryParse(connectionsText, NumberStyles.Integer, CultureInfo.CurrentCulture, out connections)) || connections < 0)
        {
            return (null, "The connections are a whole number");
        }
        return (new JobLimits { MaxBytesPerSecond = kilobytes * 1024, MaxConnections = connections > 0 ? connections : null }, null);
    }

    private static string KilobytesText(JobLimits limits) =>
        limits.MaxBytesPerSecond > 0 ? (limits.MaxBytesPerSecond / 1024).ToString(CultureInfo.CurrentCulture) : "";

    private static string ConnectionsTextOf(JobLimits limits) => limits.MaxConnections?.ToString(CultureInfo.CurrentCulture) ?? "";

    private static string NameOf(Uri reference)
    {
        if (!reference.IsAbsoluteUri)
        {
            return reference.OriginalString;
        }
        var path = Uri.UnescapeDataString(reference.AbsolutePath.TrimEnd('/'));
        var name = path[(path.LastIndexOf('/') + 1)..];
        return name.Length > 0 ? name : reference.Host.Length > 0 ? reference.Host : reference.OriginalString;
    }
}

/// <summary>
/// One file of a job, with its parts while it's transferred.
/// </summary>
public sealed partial class FileViewModel : ReactiveObject
{
    /// <summary>A view of <paramref name="file"/>.</summary>
    public FileViewModel(JobFile file)
    {
        ArgumentNullException.ThrowIfNull(file);
        Path = file.Path;
        Update(file);
    }

    /// <summary>Where it belongs within its job.</summary>
    public string Path { get; }

    /// <summary>Its name.</summary>
    [Reactive]
    public partial string Name { get; private set; } = "";

    /// <summary>How far it got, from 0 to 1.</summary>
    [Reactive]
    public partial double Fraction { get; private set; }

    /// <summary>How much moved.</summary>
    [Reactive]
    public partial string SizeText { get; private set; } = "";

    /// <summary>Where it ended up, once done.</summary>
    [Reactive]
    public partial string? Location { get; private set; }

    /// <summary>Its parts while it's transferred: each one's share of the file and how far it got.</summary>
    [Reactive]
    public partial IReadOnlyList<PartViewModel> Parts { get; private set; } = [];

    /// <summary>How many of its parts move bytes now.</summary>
    [Reactive]
    public partial int ActiveParts { get; private set; }

    /// <summary>Its parts and how many are connected, such as 4 parts, 3 connected; empty without parts.</summary>
    [Reactive]
    public partial string PartsText { get; private set; } = "";

    /// <summary>Takes in the file as it's now.</summary>
    public void Update(JobFile file)
    {
        ArgumentNullException.ThrowIfNull(file);
        Name = file.Name;
        Fraction = file.Done ? 1 : Format.Fraction(file.Transferred, file.Length);
        SizeText = file.Length is long length ? $"{Format.Bytes(file.Transferred)} of {Format.Bytes(length)}" : Format.Bytes(file.Transferred);
        Location = file.Location;
        var whole = file.Length ?? file.Parts.Sum(part => part.Length ?? 0);
        Parts = [.. file.Parts.Select(part => new PartViewModel(part, whole))];
        ActiveParts = file.Parts.Count(part => part.State == PartState.Running);
        PartsText = file.Parts.Count == 0 ? "" : $"{file.Parts.Count} parts, {ActiveParts} connected";
    }
}

/// <summary>
/// One part of a file: where it lies in the file, and how far it got.
/// </summary>
/// <param name="Part">The part</param>
/// <param name="FileLength">The file's whole length, or 0 when it isn't known</param>
public sealed record PartViewModel(JobPart Part, long FileLength)
{
    /// <summary>Its share of the file, from 0 to 1.</summary>
    public double Share => FileLength > 0 && Part.Length is long length ? (double)length / FileLength : 0;

    /// <summary>How far it got, from 0 to 1.</summary>
    public double Fraction => Part.State == PartState.Done ? 1 : Format.Fraction(Part.Transferred, Part.Length);

    /// <summary>Whether it moves bytes now.</summary>
    public bool IsRunning => Part.State == PartState.Running;

    /// <summary>Whether it waits to try again after an error.</summary>
    public bool IsRetrying => Part.State == PartState.Retrying;

    /// <summary>What it is, as a tooltip says.</summary>
    public string Text => Part.Length is long length
        ? $"{Format.Bytes(Part.Start)} to {Format.Bytes(Part.Start + length)}: {Part.State}, {Format.Bytes(Part.Transferred)}"
        : $"From {Format.Bytes(Part.Start)}: {Part.State}, {Format.Bytes(Part.Transferred)}";
}
