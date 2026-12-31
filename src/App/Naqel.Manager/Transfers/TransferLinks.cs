using System.Diagnostics;
using System.Text.Json;
using Naqel.Plugins;

namespace Naqel.Manager;

/// <summary>
/// The links transfers got their files from (<see cref="IEngineTransfer.GetLinksAsync"/>), kept with each transfer until it's removed. They're
/// kept as secrets are, as whoever has a direct link has the file.
/// </summary>
/// <param name="secrets">Where they're kept</param>
internal sealed class TransferLinks(ISecretStore secrets)
{
    private const string Key = "links";

    /// <summary>What's kept of a transfer's links; none where that can't be read.</summary>
    public async Task<IReadOnlyList<TransferFileLinks>> OfAsync(string transferId, CancellationToken cancellationToken)
    {
        try
        {
            return await secrets.GetAsync(ScopeOf(transferId), Key, cancellationToken).ConfigureAwait(false) is { } kept ? JsonSerializer.Deserialize<List<TransferFileLinks>>(kept) ?? [] : [];
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Trace.TraceWarning($"The links of the transfer {transferId} couldn't be read: {ex.Message}");
            return [];
        }
    }

    /// <summary>
    /// Keeps a transfer's links instead of those kept before, unless there are none; a transfer doesn't fail where they can't be kept.
    /// </summary>
    public async Task KeepAsync(string transferId, Func<CancellationToken, Task<IReadOnlyList<TransferFileLinks>>> linksNow, CancellationToken cancellationToken)
    {
        try
        {
            var links = await linksNow(cancellationToken).ConfigureAwait(false);
            if (links.Count == 0)
            {
                return;
            }
            await secrets.SetAsync(ScopeOf(transferId), Key, JsonSerializer.Serialize(links), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Trace.TraceWarning($"The links of the transfer {transferId} couldn't be kept: {ex.Message}");
        }
    }

    /// <summary>Forgets a transfer's links, as it's removed or starts over with another resolver.</summary>
    public Task ForgetAsync(string transferId, CancellationToken cancellationToken) => secrets.DeleteScopeAsync(ScopeOf(transferId), cancellationToken);

    private static string ScopeOf(string transferId) => $"naqel.transfer:{transferId}";
}
