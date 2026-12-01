using Naqel.Plugins;
using ReactiveUI.Reactive;
using ReactiveUI.SourceGenerators;

namespace Naqel.Presentation;

/// <summary>
/// An entry in the window's side bar: a section to show, a list of downloads, or a group of entries that folds open.
/// </summary>
public sealed partial class NavigationItem : ReactiveObject
{
    /// <summary>
    /// An entry called <paramref name="title"/> that shows <paramref name="section"/>, with only the downloads
    /// <paramref name="filter"/> lets through when it's given; a group has neither.
    /// </summary>
    public NavigationItem(string title, string icon, Section? section = null, JobFilter? filter = null)
    {
        Title = title;
        Icon = icon;
        Section = section;
        Filter = filter;
    }

    /// <summary>What it's called.</summary>
    public string Title { get; }

    /// <summary>Which icon it has, by a name the UI knows, such as <c>downloads</c> or <c>settings</c>.</summary>
    public string Icon { get; }

    /// <summary>The section it shows, or <c>null</c> for a group.</summary>
    public Section? Section { get; }

    /// <summary>Which downloads it shows, for an entry that lists downloads.</summary>
    public JobFilter? Filter { get; }

    /// <summary>The entries in a group.</summary>
    public IReadOnlyList<NavigationItem> Children { get; init; } = [];

    /// <summary>A count shown beside it, such as how many downloads it lists, or <c>null</c>.</summary>
    [Reactive]
    public partial string? Badge { get; internal set; }
}

/// <summary>
/// Which of the downloads a list shows.
/// </summary>
public enum JobFilter
{
    /// <summary>Every download.</summary>
    All,

    /// <summary>Those still to finish: queued, running, waiting for an answer or paused.</summary>
    Active,

    /// <summary>Those done, including those seeding.</summary>
    Completed,

    /// <summary>Those that failed.</summary>
    Failed
}

/// <summary>
/// What the filters let through.
/// </summary>
public static class JobFilters
{
    /// <summary>Whether a download in <paramref name="state"/> shows under <paramref name="filter"/>.</summary>
    public static bool Matches(this JobFilter filter, JobState state) => filter switch
    {
        JobFilter.Active => state is not (JobState.Completed or JobState.Seeding or JobState.Failed),
        JobFilter.Completed => state is JobState.Completed or JobState.Seeding,
        JobFilter.Failed => state == JobState.Failed,
        _ => true
    };
}
