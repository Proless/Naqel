using Microsoft.Data.Sqlite;
using Naqel.Data;
using Naqel.Manager;
using Naqel.Plugins;
using Naqel.Storage;

namespace Naqel.Application.Tests;

/// <summary>
/// The SQLite database: what each store keeps comes back as it was, also after reopening, and secrets are never in
/// the file as they were given.
/// </summary>
public sealed class DatabaseTests : IAsyncLifetime
{
    private readonly string _temp = Path.Combine(Path.GetTempPath(), "NaqelDataTests", Guid.NewGuid().ToString("N"));
    private readonly List<NaqelDatabase> _databases = [];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private string File => Path.Combine(_temp, "naqel.db");

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public async ValueTask DisposeAsync()
    {
        foreach (var database in _databases)
        {
            await database.DisposeAsync();
        }
        try
        {
            Directory.Delete(_temp, recursive: true);
        }
        catch (IOException)
        {
            // Left for the system to clean up
        }
    }

    private async Task<NaqelDatabase> OpenAsync(string keys = "keys")
    {
        var database = await NaqelDatabase.OpenAsync(File, new DataProtectionSecretProtector(Path.Combine(_temp, keys)), Token);
        _databases.Add(database);
        return database;
    }

    // What's in a column, read past the stores
    private async Task<List<string>> ColumnAsync(string sql)
    {
        await using var connection = new SqliteConnection($"Data Source={File};Pooling=False");
        await connection.OpenAsync(Token);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        var values = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(Token);
        while (await reader.ReadAsync(Token))
        {
            values.Add(reader.GetString(0));
        }
        return values;
    }

    private static JobInfo Job(string id, JobState state = JobState.Transferring) => new()
    {
        Id = id,
        Reference = new Uri("https://example.test/files/a b.bin"),
        Destination = new Uri("location://downloads/"),
        Engine = "naqel",
        Resolver = "real-debrid",
        State = state,
        Added = new DateTimeOffset(2026, 11, 21, 10, 0, 0, TimeSpan.FromHours(1)),
        Completed = state == JobState.Completed ? new DateTimeOffset(2026, 11, 21, 10, 5, 0, TimeSpan.Zero) : null,
        Progress = new JobSnapshot
        {
            State = state,
            Transferred = 500,
            Total = 1_000,
            Rate = 12.5,
            Files =
            [
                new JobFile("a b.bin", "a b.bin", 1_000, 500, Done: false) { Parts = [new JobPart(0, 500, 500, PartState.Done), new JobPart(500, 500, 0, PartState.Waiting)] },
                new JobFile("c.bin", "c.bin", null, 0, Done: true, "/downloads/c.bin")
            ]
        },
        Limits = new JobLimits { MaxBytesPerSecond = 2_048, MaxConnections = 2 },
        WriteMode = WriteMode.Fail,
        Settings = new Dictionary<string, string>(StringComparer.Ordinal) { ["quality"] = "720" },
        Labels = new HashSet<string>(["video", "later"], StringComparer.Ordinal),
        GivenTitle = "A film",
        AddedBy = "Some.Plugin",
        ByRules = true,
        Folder = "films",
        Move = true,
        MovedTo = ["archive", "nas"],
        ContinuedAs = ["next", "another"],
        ContinuedFrom = "before",
        FollowUpProblem = "One\nTwo",
        HasLinkPasswords = true,
        Error = state == JobState.Failed ? new JobError(TransferErrorKind.Network, "It broke", IsTransient: true) : null
    };

    // Records compare collections by reference, so those are compared apart
    private static readonly HashSet<string> NoLabels = [];
    private static readonly Dictionary<string, string> NoSettings = [];
    private static readonly string[] NoNames = [];
    private static readonly JobFile[] NoFiles = [];
    private static readonly JobPart[] NoParts = [];
    private static readonly EngineFact[] NoFacts = [];

    private static IEnumerable<(JobFile File, string Parts)> Shape(IEnumerable<JobFile> files) =>
        files.Select(file => (file with { Parts = NoParts }, string.Join("; ", file.Parts)));

    private static void AssertSame(JobInfo expected, JobInfo actual)
    {
        Assert.Equal(expected with { Progress = JobSnapshot.Empty, Labels = NoLabels, MovedTo = NoNames, ContinuedAs = NoNames, Settings = NoSettings },
            actual with { Progress = JobSnapshot.Empty, Labels = NoLabels, MovedTo = NoNames, ContinuedAs = NoNames, Settings = NoSettings });
        Assert.Equal(expected.Progress with { Files = NoFiles, Facts = NoFacts }, actual.Progress with { Files = NoFiles, Facts = NoFacts });
        Assert.Equal(Shape(expected.Progress.Files), Shape(actual.Progress.Files));
        Assert.Equal(expected.Progress.Facts, actual.Progress.Facts);
        Assert.Equal(expected.Labels.Order(), actual.Labels.Order());
        Assert.Equal(expected.MovedTo, actual.MovedTo);
        Assert.Equal(expected.ContinuedAs, actual.ContinuedAs);
        Assert.Equal(expected.Settings, actual.Settings);
    }

    [Fact]
    public async Task Jobs_come_back_whole_in_the_order_they_were_added_and_saving_again_keeps_their_place()
    {
        var database = await OpenAsync();
        await database.Jobs.SaveAsync([new StoredJob(Job("b"), "engine-b")], Token);
        await database.Jobs.SaveAsync([new StoredJob(Job("a", JobState.Failed), null)], Token);
        await database.Jobs.SaveAsync([new StoredJob(Job("b", JobState.Completed), "engine-b2")], Token);
        await database.DisposeAsync();

        var reopened = await OpenAsync();
        var jobs = await reopened.Jobs.LoadAsync(Token);

        Assert.Equal(["b", "a"], jobs.Select(job => job.Job.Id));
        AssertSame(Job("b", JobState.Completed), jobs[0].Job);
        Assert.Equal("engine-b2", jobs[0].EngineJobId);
        AssertSame(Job("a", JobState.Failed), jobs[1].Job);
        Assert.Null(jobs[1].EngineJobId);
    }

    [Fact]
    public async Task Several_jobs_are_kept_and_forgotten_in_one_step()
    {
        var database = await OpenAsync();
        await database.Jobs.AddAsync([.. "abcd".Select(id => new StoredJob(Job($"{id}"), null))], Token);
        await database.Jobs.SetEngineStateAsync("b", "checkpoint", "one", Token);
        await database.Jobs.SetEngineStateAsync("d", "checkpoint", "two", Token);

        await database.Jobs.SaveAsync([new StoredJob(Job("c", JobState.Paused), null), new StoredJob(Job("a", JobState.Failed), "engine-a")], Token);
        await database.Jobs.DeleteAsync(["b", "missing"], Token);

        var jobs = await database.Jobs.LoadAsync(Token);
        Assert.Equal([("a", JobState.Failed), ("c", JobState.Paused), ("d", Job("d").State)], jobs.Select(job => (job.Job.Id, job.Job.State)));
        Assert.Equal("engine-a", jobs[0].EngineJobId);
        Assert.Null(await database.Jobs.GetEngineStateAsync("b", "checkpoint", Token));
        Assert.Equal("two", await database.Jobs.GetEngineStateAsync("d", "checkpoint", Token));
    }

    [Fact]
    public async Task Jobs_added_together_are_kept_in_their_order_or_not_at_all()
    {
        var database = await OpenAsync();
        // In no other order, such as the alphabet's
        var ids = Enumerable.Range(0, 200).Select(n => $"{(n * 37) % 200}").ToList();
        await database.Jobs.SaveAsync([new StoredJob(Job("first"), null)], Token);
        await database.Jobs.AddAsync([.. ids.Select(id => new StoredJob(Job(id), null))], Token);

        await Assert.ThrowsAnyAsync<Exception>(() => database.Jobs.AddAsync([new StoredJob(Job("new"), null), new StoredJob(Job("first"), null)], Token));

        var jobs = await database.Jobs.LoadAsync(Token);
        Assert.Equal(["first", .. ids], jobs.Select(job => job.Job.Id));
        AssertSame(Job(ids[0]), jobs[1].Job);
    }

    [Fact]
    public async Task Engine_state_is_kept_by_job_and_key_and_goes_with_its_job()
    {
        var database = await OpenAsync();
        await database.Jobs.SaveAsync([new StoredJob(Job("a"), null)], Token);
        await database.Jobs.SetEngineStateAsync("a", "checkpoint", "one", Token);
        await database.Jobs.SetEngineStateAsync("a", "checkpoint", "two", Token);
        await database.Jobs.SetEngineStateAsync("a", "files", "[]", Token);
        await database.Jobs.SetEngineStateAsync("b", "checkpoint", "other", Token);

        Assert.Equal("two", await database.Jobs.GetEngineStateAsync("a", "checkpoint", Token));
        await database.Jobs.SetEngineStateAsync("a", "files", null, Token);
        Assert.Null(await database.Jobs.GetEngineStateAsync("a", "files", Token));

        await database.Jobs.DeleteAsync(["a"], Token);

        Assert.Empty(await database.Jobs.LoadAsync(Token));
        Assert.Null(await database.Jobs.GetEngineStateAsync("a", "checkpoint", Token));
        Assert.Equal("other", await database.Jobs.GetEngineStateAsync("b", "checkpoint", Token));
    }

    [Fact]
    public async Task Settings_are_kept_by_scope_and_secret_ones_only_encrypted()
    {
        var database = await OpenAsync();
        await database.Settings.SetAsync("plugin", [new("greeting", "hi"), new("token", "s3cret-value", Secret: true), new("gone", "soon")], Token);
        await database.Settings.SetAsync("other", [new("greeting", "hi")], Token);
        await database.Settings.SetAsync("plugin", [new("gone", null), new("greeting", "hello"), new("never", null)], Token);

        var values = await database.Settings.GetAllAsync("plugin", Token);

        Assert.Equal(new Dictionary<string, string> { ["greeting"] = "hello", ["token"] = "s3cret-value" }, values);
        var kept = await ColumnAsync("SELECT Value FROM Settings WHERE Scope = 'plugin'");
        Assert.Contains("hello", kept);
        Assert.DoesNotContain(kept, value => value.Contains("s3cret", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Secrets_are_encrypted_and_one_that_cant_be_decrypted_is_gone()
    {
        var database = await OpenAsync();
        await database.Secrets.SetAsync("naqel.account:cloud:alice", "refresh", "refresh-token", Token);
        await database.Secrets.SetAsync("naqel.account:cloud:alice", "other", "x", Token);
        await database.Secrets.SetAsync("naqel.account:cloud:bob", "refresh", "bobs-token", Token);

        Assert.Equal("refresh-token", await database.Secrets.GetAsync("naqel.account:cloud:alice", "refresh", Token));
        Assert.DoesNotContain(await ColumnAsync("SELECT Value FROM Secrets"), value => value.Contains("token", StringComparison.Ordinal));

        await database.Secrets.DeleteScopeAsync("naqel.account:cloud:alice", Token);
        Assert.Null(await database.Secrets.GetAsync("naqel.account:cloud:alice", "refresh", Token));
        await database.DisposeAsync();

        // Other keys, as when the key folder was lost: the secret can't be read, which is the same as not having it
        var elsewhere = await OpenAsync(keys: "other-keys");
        Assert.Null(await elsewhere.Secrets.GetAsync("naqel.account:cloud:bob", "refresh", Token));
    }

    [Fact]
    public async Task Storage_locations_come_back_in_order_with_their_secret_settings_encrypted()
    {
        var database = await OpenAsync();
        await database.SaveLocationAsync(new StoredLocation("nas", "sftp")
        {
            Settings = new Dictionary<string, string> { ["host"] = "nas.local" },
            Secrets = new Dictionary<string, string> { ["password"] = "pa55word" }
        }, Token);
        await database.SaveLocationAsync(new StoredLocation("downloads", "folder") { Settings = new Dictionary<string, string> { ["path"] = "/a" } }, Token);
        await database.SaveLocationAsync(new StoredLocation("downloads", "folder") { Settings = new Dictionary<string, string> { ["path"] = "/b" } }, Token);
        Assert.False(await database.DeleteLocationAsync("missing", Token));
        await database.DisposeAsync();

        var reopened = await OpenAsync();
        var locations = await reopened.LoadLocationsAsync(Token);

        Assert.Equal(["nas", "downloads"], locations.Select(location => location.Name));
        Assert.Equal("nas.local", locations[0].Settings["host"]);
        Assert.Equal("pa55word", locations[0].Secrets["password"]);
        Assert.Equal("/b", locations[1].Settings["path"]);
        Assert.Empty(locations[1].Secrets);
        Assert.DoesNotContain(await ColumnAsync("SELECT coalesce(Secrets, '') FROM Locations"), value => value.Contains("pa55word", StringComparison.Ordinal));

        Assert.True(await reopened.DeleteLocationAsync("nas", Token));
        Assert.Equal(["downloads"], (await reopened.LoadLocationsAsync(Token)).Select(location => location.Name));
    }

    [Fact]
    public async Task Many_writes_at_once_all_land()
    {
        var database = await OpenAsync();

        await Task.WhenAll(Enumerable.Range(0, 40).Select(i => i % 2 == 0
            ? database.Jobs.SaveAsync([new StoredJob(Job($"job-{i}"), null)], Token)
            : database.Jobs.SetEngineStateAsync($"job-{i - 1}", "checkpoint", $"{i}", Token)));

        Assert.Equal(20, (await database.Jobs.LoadAsync(Token)).Count);
        Assert.Equal("1", await database.Jobs.GetEngineStateAsync("job-0", "checkpoint", Token));
    }
}
