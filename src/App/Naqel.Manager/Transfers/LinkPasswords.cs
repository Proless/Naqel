using System.Text.Json;
using Naqel.Plugins;

namespace Naqel.Manager;

/// <summary>
/// The links of a transfer with a user name and password in them, such as <c>https://me:secret@example.com/file</c>, which only its
/// engine gets: whatever else shows or keeps the transfer has them without.
/// </summary>
/// <param name="Reference">The transfer's link, or <c>null</c> where there's nothing secret in it</param>
/// <param name="Destination">Where the transfer goes, likewise</param>
internal sealed record LinkPasswords(Uri? Reference, Uri? Destination)
{
    /// <summary>Those of a transfer as it's added, or <c>null</c> where its links have none.</summary>
    public static LinkPasswords? Of(TransferInfo transfer)
    {
        var (reference, destination) = (HasOne(transfer.Reference), HasOne(transfer.Destination));
        return reference || destination ? new LinkPasswords(reference ? transfer.Reference : null, destination ? transfer.Destination : null) : null;
    }

    /// <summary>A transfer as it's shown and kept: its links, and what it says went wrong, without the passwords.</summary>
    public TransferInfo Hide(TransferInfo transfer) => transfer with
    {
        Reference = Without(transfer.Reference),
        Destination = Without(transfer.Destination),
        Error = Hide(transfer.Error),
        Progress = transfer.Progress.Error == null ? transfer.Progress : transfer.Progress with { Error = Hide(transfer.Progress.Error) }
    };

    /// <summary>A link without the user name and password in it, or as it is where it has none.</summary>
    public static Uri Without(Uri link) => HasOne(link) ? new Uri(link.GetComponents(UriComponents.AbsoluteUri & ~UriComponents.UserInfo, UriFormat.UriEscaped)) : link;

    /// <summary>A transfer's link as its engine gets it, unless it isn't the same link anymore.</summary>
    public static Uri Whole(Uri shown, Uri? whole) => whole != null && Without(whole) == shown ? whole : shown;

    private TransferError? Hide(TransferError? error) => error == null ? null : error with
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
/// Keeps the transfers' <see cref="LinkPasswords"/> as secrets are, until the transfer is removed.
/// </summary>
/// <param name="secrets">Where they're kept</param>
internal sealed class KeptLinkPasswords(ISecretStore secrets)
{
    private const string Key = "links";

    public Task KeepAsync(string transferId, LinkPasswords passwords, CancellationToken cancellationToken) =>
        secrets.SetAsync(ScopeOf(transferId), Key, JsonSerializer.Serialize(passwords), cancellationToken);

    /// <summary>A transfer's, or <c>null</c> where it has none. Only those of transfers that say they have some are looked for, as Naqel
    /// starts; one the rules place may have got one with its place.</summary>
    public async Task<LinkPasswords?> OfAsync(TransferInfo transfer, CancellationToken cancellationToken) =>
        (transfer.HasLinkPasswords || transfer.ByRules) && await secrets.GetAsync(ScopeOf(transfer.Id), Key, cancellationToken).ConfigureAwait(false) is { } kept ? JsonSerializer.Deserialize<LinkPasswords>(kept) : null;

    public Task ForgetAsync(string transferId, CancellationToken cancellationToken) => secrets.DeleteScopeAsync(ScopeOf(transferId), cancellationToken);

    // Beside what's kept of the links it got its files from, which goes as it starts over with another resolver
    private static string ScopeOf(string transferId) => $"naqel.transfer-passwords:{transferId}";
}
