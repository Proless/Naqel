// Runs Naqel from the console, on its data folder, through Naqel.Contracts only, as a UI would:
//   Naqel.ConsoleHost <link or path> [<link or path> ...] [--to <folder>] [--jobs <n>] [--connections <n>] [--data <folder>]
//   Naqel.ConsoleHost plugins list [--data <folder>]
//   Naqel.ConsoleHost plugins search [<text>] [--source <feed>] [--data <folder>]
//   Naqel.ConsoleHost plugins install <id> [--version <v>] [--source <feed>] [--data <folder>]
//   Naqel.ConsoleHost plugins remove <id> [--data <folder>]
// The data folder (default ./naqel-data) keeps the database, the plugins and the keys for secrets, so jobs, storage
// locations, settings and accounts survive from one run to the next. Files and folders work without plugins; HTTP
// links need the HTTP plugin (Naqel.Plugin.Http), which the catalog installs from a feed, such as a folder holding
// its package; --source makes the feed the catalog's source from then on. Installs and removals take effect on the
// next run. Every link becomes a job; at most --jobs run at once (default 2), each over at most --connections
// connections (default 4). The folder (default ./downloads) is the storage location "downloads", so the jobs save to
// location://downloads/. While they run, press p to pause them, r to resume them, and q to quit; questions from
// plugins are asked on the console.

using System.Globalization;
using Naqel.Application;
using Naqel.Contracts;
using Naqel.Plugins;

var positional = new List<string>();
var folder = Path.Combine(Environment.CurrentDirectory, "downloads");
var data = Path.Combine(Environment.CurrentDirectory, "naqel-data");
var maxJobs = 2;
var connections = 4;
string? source = null;
string? version = null;
for (var i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--to" when i + 1 < args.Length:
            folder = Path.GetFullPath(args[++i]);
            break;
        case "--data" when i + 1 < args.Length:
            data = Path.GetFullPath(args[++i]);
            break;
        case "--jobs" when i + 1 < args.Length:
            maxJobs = int.Parse(args[++i], CultureInfo.InvariantCulture);
            break;
        case "--connections" when i + 1 < args.Length:
            connections = int.Parse(args[++i], CultureInfo.InvariantCulture);
            break;
        case "--source" when i + 1 < args.Length:
            source = args[++i];
            break;
        case "--version" when i + 1 < args.Length:
            version = args[++i];
            break;
        default:
            positional.Add(args[i]);
            break;
    }
}
if (positional.Count == 0)
{
    Console.WriteLine("Usage: Naqel.ConsoleHost <link or path> [...] [--to <folder>] [--jobs <n>] [--connections <n>] [--data <folder>]");
    Console.WriteLine("       Naqel.ConsoleHost plugins list | search [<text>] | install <id> [--version <v>] | remove <id> [--source <feed>]");
    return 2;
}

await using var app = await NaqelApp.StartAsync(new NaqelAppOptions { DataDirectory = data });
INaqel naqel = app;
var settings = await naqel.Settings.GetAsync();
if (source != null)
{
    var feed = Uri.TryCreate(source, UriKind.Absolute, out var url) && url.Scheme is "http" or "https" ? source : Path.GetFullPath(source);
    settings = await naqel.Settings.SetAsync(settings with { PluginSources = [new PluginSource("Feed", feed)] });
}
if (positional is ["plugins", .. var command])
{
    return await PluginsAsync(naqel, [.. command], version);
}

foreach (var plugin in await naqel.Plugins.ListAsync())
{
    if (plugin.Status == PluginStatus.Failed)
    {
        Console.WriteLine($"Plugin {plugin.Id} didn't load: {plugin.Problem}");
    }
}
Console.WriteLine($"Plugins: {string.Join(", ", (await naqel.Plugins.ListAsync()).Where(plugin => plugin is { BuiltIn: false, Status: PluginStatus.Loaded }).Select(plugin => $"{plugin.Name} {plugin.Version}").DefaultIfEmpty("none"))}");

// The folder is the location "downloads"; a different folder than last time replaces it
var downloads = (await naqel.Locations.ListAsync()).FirstOrDefault(location => location.Name == "downloads");
if (downloads?.Settings.GetValueOrDefault("path") != folder)
{
    if (downloads != null)
    {
        await naqel.Locations.RemoveAsync("downloads");
    }
    downloads = await naqel.Locations.AddAsync(new AddLocationRequest("downloads", NaqelApp.FolderKind) { Settings = new Dictionary<string, string> { ["path"] = folder } });
}
if (settings.MaxActiveJobs != maxJobs)
{
    await naqel.Settings.SetAsync(settings with { MaxActiveJobs = maxJobs });
}

using var quitting = new CancellationTokenSource();
var interactive = !Console.IsInputRedirected;
var added = new HashSet<string>(StringComparer.Ordinal);
var watching = WatchAsync(naqel, interactive, quitting.Token);

foreach (var link in positional.Select(text => Uri.TryCreate(text, UriKind.Absolute, out var uri) ? uri : new Uri(Path.GetFullPath(text))))
{
    try
    {
        var job = await naqel.Jobs.AddAsync(new AddJobRequest(link) { Destination = downloads.Uri, Limits = new JobLimits { MaxConnections = connections } });
        added.Add(job.Id);
    }
    catch (NaqelException ex) when (ex.Code == NaqelErrorCode.UnsupportedLink)
    {
        Console.WriteLine($"Can't add {link}: {ex.Message}; for HTTP links, install the HTTP plugin");
    }
}
if (added.Count == 0)
{
    return 1;
}
Console.WriteLine($"{added.Count} jobs, saving to {folder}. Keys: p pause, r resume, q quit.");

try
{
    while (true)
    {
        var jobs = (await naqel.Jobs.ListAsync()).Where(job => added.Contains(job.Id)).ToList();
        if (interactive && Console.KeyAvailable)
        {
            switch (Console.ReadKey(intercept: true).KeyChar)
            {
                case 'p':
                    foreach (var job in jobs.Where(job => job.State is not (JobState.Paused or JobState.Completed or JobState.Failed or JobState.Finishing)))
                    {
                        await naqel.Jobs.PauseAsync(job.Id);
                    }
                    break;
                case 'r':
                    foreach (var job in jobs.Where(job => job.State is JobState.Paused or JobState.Failed))
                    {
                        await naqel.Jobs.ResumeAsync(job.Id);
                    }
                    break;
                case 'q':
                    return 0;
            }
        }
        if (jobs.All(job => job.State is JobState.Completed or JobState.Failed))
        {
            return jobs.Any(job => job.State == JobState.Failed) ? 1 : 0;
        }
        foreach (var job in jobs.Where(job => job.State == JobState.Transferring))
        {
            Console.WriteLine($"  {Name(job),-30} {Percent(job.Progress),5} {job.Progress.Rate / 1024 / 1024,6:0.00} MB/s");
        }
        await Task.Delay(1_000);
    }
}
finally
{
    await quitting.CancelAsync();
    await watching;
}

static async Task<int> PluginsAsync(INaqel naqel, string[] command, string? version)
{
    try
    {
        switch (command)
        {
            case ["list"]:
                foreach (var plugin in (await naqel.Plugins.ListAsync()).Where(plugin => !plugin.BuiltIn))
                {
                    var status = plugin.Status switch
                    {
                        PluginStatus.Failed => $"  (didn't load: {plugin.Problem})",
                        PluginStatus.Pending => "  (installed on the next run)",
                        _ => ""
                    };
                    var change = plugin.PendingRemoval ? "  (removed on the next run)" : plugin.PendingVersion is { } next && plugin.Status != PluginStatus.Pending ? $"  (updated to {next} on the next run)" : "";
                    Console.WriteLine($"{plugin.Id} {plugin.PendingVersion ?? plugin.Version}  {plugin.Name}{status}{change}");
                }
                return 0;
            case ["search", .. var text]:
                foreach (var package in await naqel.Plugins.SearchAsync(string.Join(' ', text)))
                {
                    Console.WriteLine($"{package.Id} {package.Version}  {package.Title}{(package.Compatible ? "" : "  (built for another Naqel)")}");
                }
                return 0;
            case ["install", var id]:
                await naqel.Plugins.InstallAsync(id, version);
                Console.WriteLine($"{id} is installed on the next run");
                return 0;
            case ["remove", var id]:
                await naqel.Plugins.RemoveAsync(id);
                Console.WriteLine($"{id} is removed on the next run");
                return 0;
            default:
                Console.WriteLine("Usage: plugins list | search [<text>] | install <id> [--version <v>] | remove <id> [--source <feed>]");
                return 2;
        }
    }
    catch (NaqelException ex)
    {
        Console.WriteLine($"{ex.Code}: {ex.Message}");
        return 1;
    }
}

// Shows what happens to the jobs as it happens, also to those of earlier runs that continue, and asks plugins'
// questions on the console, or declines them when there's no one to answer
static async Task WatchAsync(INaqel naqel, bool interactive, CancellationToken cancellationToken)
{
    try
    {
        await foreach (var naqelEvent in naqel.SubscribeAsync(cancellationToken))
        {
            switch (naqelEvent)
            {
                case JobChanged changed when Describe(changed) is { } what:
                    Console.WriteLine($"{changed.Time.ToLocalTime():HH:mm:ss} job {changed.Job.Id[..6]} {what}");
                    break;
                case InteractionAsked asked:
                    _ = AnswerAsync(naqel, asked.Interaction, interactive);
                    break;
            }
        }
    }
    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
    {
        // Quitting
    }
}

static string? Describe(JobChanged changed) => changed.Kind switch
{
    JobEventKind.Started => "started",
    JobEventKind.StateChanged => changed.Job.State.ToString().ToLowerInvariant(),
    JobEventKind.Completed => $"completed: {string.Join(", ", changed.Job.Progress.Files.Select(file => file.Location))}",
    JobEventKind.Failed => $"failed: {changed.Job.Error?.Kind}, {changed.Job.Error?.Message}",
    JobEventKind.Removed => "removed",
    _ => null
};

static async Task AnswerAsync(INaqel naqel, InteractionInfo question, bool interactive)
{
    await Task.Yield();
    var request = question.Request;
    InteractionAnswer answer;
    if (!interactive)
    {
        answer = InteractionAnswer.Declined;
    }
    else
    {
        // The question and what it's about, the pages its buttons open, each of its fields in turn, and which button
        // answers it where it has several; nothing typed declines it
        Console.WriteLine();
        Console.WriteLine(request.Title + (request.View.Title is { } about ? $" ({about})" : ""));
        foreach (var page in request.View.Blocks.OfType<ActionsBlock>().SelectMany(block => block.Actions).Where(button => button.Url != null))
        {
            Console.WriteLine($"{page.Title}: {page.Url}");
        }
        var values = new Dictionary<string, string>();
        var answers = request.Answers.ToList();
        string? Ask(string what)
        {
            Console.WriteLine(what);
            Console.Write("> ");
            return Console.ReadLine() is { Length: > 0 } text ? text : null;
        }
        answer = InteractionAnswer.Declined;
        foreach (var field in request.View.Blocks.OfType<FieldsBlock>().SelectMany(block => block.Fields))
        {
            if (Ask(field.Title + (field.Choices.Count > 0 ? ": " + string.Join(", ", field.Choices) : "")) is not { } value)
            {
                answers.Clear();
                break;
            }
            values[field.Key] = value;
        }
        var button = answers.Count > 1 ? Ask("Answer with: " + string.Join(", ", answers.Select(each => each.Key))) : answers.FirstOrDefault()?.Key;
        if (answers.Any(each => each.Key == button))
        {
            answer = new InteractionAnswer(button) { Values = values };
        }
    }
    try
    {
        await naqel.Interactions.AnswerAsync(question.Id, answer);
    }
    catch (NaqelException ex) when (ex.Code == NaqelErrorCode.NotFound)
    {
        // It stopped waiting meanwhile, such as when its job was paused
    }
}

static string Name(JobInfo job) => job.Progress.Files is [var file] ? file.Name : job.Reference.Segments[^1];

static string Percent(JobSnapshot progress) => progress.Total is > 0 ? $"{(double)progress.Transferred / progress.Total.Value:P0}" : "?";
