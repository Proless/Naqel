using Naqel.Plugins;

namespace Naqel.Presentation.Tests;

/// <summary>
/// How a job, its files and their parts are shown, from what Naqel reports; and how sizes, speeds and times read.
/// </summary>
public sealed class JobViewModelTests
{
    private static readonly JobInfo Job = new()
    {
        Id = "job",
        Reference = new Uri("https://example.test/files/movie%20night.mkv?token=x"),
        Destination = new Uri("location://downloads/"),
        Engine = "naqel",
        State = JobState.Transferring
    };

    private static JobViewModel View(JobInfo job) => new(new NoNaqel(), job);

    [Fact]
    public void A_running_job_shows_how_far_it_got_how_fast_and_how_long_is_left()
    {
        var view = View(Job with
        {
            Progress = new JobSnapshot { Transferred = 25 * 1024 * 1024, Total = 100 * 1024 * 1024, Rate = 1024 * 1024 }
        });

        Assert.Equal("movie night.mkv", view.Name);
        Assert.Equal(0.25, view.Fraction);
        Assert.Equal($"{Format.Bytes(25 * 1024 * 1024)} of {Format.Bytes(100 * 1024 * 1024)}", view.SizeText);
        Assert.Equal(Format.Rate(1024 * 1024), view.RateText);
        Assert.Equal("1 min 15 s", view.RemainingText);
        Assert.True(view.CanPause);
        Assert.False(view.CanResume);
    }

    [Fact]
    public void A_files_parts_show_their_share_of_it_and_how_far_each_got()
    {
        var view = View(Job);
        var file = new JobFile("", "movie.mkv", 1_000, 450, Done: false)
        {
            Parts = [new JobPart(0, 500, 400, PartState.Running), new JobPart(500, 250, 50, PartState.Retrying), new JobPart(750, 250, 0, PartState.Waiting)]
        };

        view.UpdateProgress(new JobSnapshot { Transferred = 450, Total = 1_000, Files = [file] });

        var shown = Assert.Single(view.Files);
        Assert.Equal("movie.mkv", view.Name);
        Assert.Equal([0.5, 0.25, 0.25], shown.Parts.Select(part => part.Share));
        Assert.Equal([0.8, 0.2, 0.0], shown.Parts.Select(part => part.Fraction));
        Assert.Equal(1, shown.ActiveParts);
        Assert.Equal("3 parts, 1 connected", shown.PartsText);
        Assert.True(shown.Parts[1].IsRetrying);

        // The next report keeps the file's view model, so the UI doesn't start over
        view.UpdateProgress(new JobSnapshot { Transferred = 1_000, Total = 1_000, Files = [file with { Transferred = 1_000, Done = true, Parts = [] }] });
        Assert.Same(shown, Assert.Single(view.Files));
        Assert.Empty(shown.Parts);
        Assert.Equal(1, shown.Fraction);
    }

    [Fact]
    public void A_failed_job_says_why_and_can_be_tried_again()
    {
        var view = View(Job with { State = JobState.Failed, Error = new JobError(TransferErrorKind.Network, "The connection dropped", IsTransient: true) });

        Assert.Equal("The connection dropped (Network)", view.ErrorText);
        Assert.True(view.CanResume);
        Assert.False(view.CanPause);
        Assert.Equal("", view.RateText);
    }

    [Fact]
    public void A_limit_being_typed_isnt_undone_by_the_next_report()
    {
        var view = View(Job with { Limits = new JobLimits { MaxBytesPerSecond = 100 * 1000 } });
        Assert.Equal("100", view.LimitText);

        view.LimitText = "20";
        view.Update(Job with { Limits = new JobLimits { MaxBytesPerSecond = 100 * 1000 } });

        Assert.Equal("20", view.LimitText);
    }

    [Fact]
    public void Sizes_speeds_and_times_read_as_people_say_them()
    {
        Assert.Equal("512 B", Format.Bytes(512));
        Assert.Equal(Format.Bytes(1500), $"{1.5:0.#} KB");
        Assert.Equal("5 MB", Format.Bytes(5_000_000));
        Assert.Equal("999 B", Format.Bytes(999));
        Assert.Equal("", Format.Rate(0));
        Assert.Equal("", Format.Remaining(10, null, 100));
        Assert.Equal("2 h 0 min", Format.Remaining(0, 7_200, 1));
        Assert.Equal("1 s", Format.Remaining(999, 1_000, 10_000));
        Assert.Equal(0, Format.Fraction(5, null));
    }

    // The view model's own operations aren't used here
    private sealed class NoNaqel : Contracts.INaqel
    {
        public Contracts.IJobOperations Jobs => throw new NotSupportedException();

        public Contracts.ILocationOperations Locations => throw new NotSupportedException();

        public Contracts.IInteractionOperations Interactions => throw new NotSupportedException();

        public Contracts.IAccountOperations Accounts => throw new NotSupportedException();

        public Contracts.IPluginOperations Plugins => throw new NotSupportedException();

        public Contracts.ISettingsOperations Settings => throw new NotSupportedException();

        public Task<Contracts.NaqelInfo> GetInfoAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public IAsyncEnumerable<Contracts.NaqelEvent> SubscribeAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
