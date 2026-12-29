using System.Text.Json;
using Naqel.Plugins;

namespace Naqel.Manager;

/// <summary>
/// The links of a job with a user name and password in them, such as <c>https://me:secret@example.com/file</c>, which only its
/// engine gets: whatever else shows or keeps the job has them without.
/// </summary>
/// <param name="Reference">The job's link, or <c>null</c> where there's nothing secret in it</param>
/// <param name="Destination">Where the job goes, likewise</param>
internal sealed record LinkPasswords(Uri? Reference, Uri? Destination)
{
    /// <summary>Those of a job as it's added, or <c>null</c> where its links have none.</summary>
    public static LinkPasswords? Of(JobInfo job)
    {
        var (reference, destination) = (HasOne(job.Reference), HasOne(job.Destination));
        return reference || destination ? new LinkPasswords(reference ? job.Reference : null, destination ? job.Destination : null) : null;
    }

    /// <summary>A job as it's shown and kept: its links, and what it says went wrong, without the passwords.</summary>
    public JobInfo Hide(JobInfo job) => job with
    {
        Reference = Without(job.Reference),
        Destination = Without(job.Destination),
        Error = Hide(job.Error),
        Progress = job.Progress.Error == null ? job.Progress : job.Progress with { Error = Hide(job.Progress.Error) }
    };

    /// <summary>A link without the user name and password in it, or as it is where it has none.</summary>
    public static Uri Without(Uri link) => HasOne(link) ? new Uri(link.GetComponents(UriComponents.AbsoluteUri & ~UriComponents.UserInfo, UriFormat.UriEscaped)) : link;

    /// <summary>A job's link as its engine gets it, unless it isn't the same link anymore.</summary>
    public static Uri Whole(Uri shown, Uri? whole) => whole != null && Without(whole) == shown ? whole : shown;

    private JobError? Hide(JobError? error) => error == null ? null : error with
    {
        Message = Hide(error.Message),
        Arguments = error.Arguments.ToDictionary(argument => argument.Key, argument => Hide(argument.Value))
    };

    // A link is written in a message as it was typed, or as Uri writes it, with some of its escapes undone
    private string Hide(string text) => new[] { Reference, Destination }.OfType<Uri>()
        .SelectMany(link => new[] { link.UserInfo, link.GetComponents(UriComponents.UserInfo, UriFormat.SafeUnescaped), Uri.UnescapeDataString(link.UserInfo) })
        .Aggregate(text, (hidden, signIn) => hidden.Replace(signIn + "@", "", StringComparison.Ordinal));

    private static bool HasOne(Uri link) => link is { IsAbsoluteUri: true, UserInfo.Length: > 0, Host.Length: > 0 };
}

/// <summary>
/// Keeps the jobs' <see cref="LinkPasswords"/> as secrets are, until the job is removed.
/// </summary>
/// <param name="secrets">Where they're kept</param>
internal sealed class KeptLinkPasswords(ISecretStore secrets)
{
    private const string Key = "links";

    /// <summary>What a job that has some says so with in its data, so that only its are looked for as Naqel starts;
    /// one the rules place may have got one with its place.</summary>
    private const string Mark = "linkPasswords";

    /// <summary>A job marked as having some.</summary>
    public static JobInfo Marked(JobInfo job) => job with { Data = new Dictionary<string, string>(job.Data, StringComparer.Ordinal) { [Mark] = "true" } };

    public Task KeepAsync(string jobId, LinkPasswords passwords, CancellationToken cancellationToken) =>
        secrets.SetAsync(ScopeOf(jobId), Key, JsonSerializer.Serialize(passwords), cancellationToken);

    /// <summary>A job's, or <c>null</c> where it has none.</summary>
    public async Task<LinkPasswords?> OfAsync(JobInfo job, CancellationToken cancellationToken) =>
        (job.Data.ContainsKey(Mark) || job.Data.ContainsKey(JobData.ByRules)) && await secrets.GetAsync(ScopeOf(job.Id), Key, cancellationToken).ConfigureAwait(false) is { } kept ? JsonSerializer.Deserialize<LinkPasswords>(kept) : null;

    public Task ForgetAsync(string jobId, CancellationToken cancellationToken) => secrets.DeleteScopeAsync(ScopeOf(jobId), cancellationToken);

    // Beside what's kept of the links it got its files from, which goes as it starts over with another resolver
    private static string ScopeOf(string jobId) => $"naqel.job-passwords:{jobId}";
}
