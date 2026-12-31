using Naqel.Plugins;

namespace Naqel.Manager.Tests;

/// <summary>
/// The manager's transfers, as anyone outside its lock sees them.
/// </summary>
public sealed class TransferTableTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static ManagedTransfer TransferOf(string id) => new(
        new TransferInfo { Id = id, Reference = new Uri("fake://" + id), Destination = new Uri("file:///downloads/"), Engine = "fake" }, engine: null, engineTransferId: null);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Whoever_is_told_of_an_event_finds_the_transfers_as_it_left_them(bool together)
    {
        var transfers = new TransferTable(new MemoryTransferStore(), TimeProvider.System, Token);
        var (first, second) = (TransferOf("a"), TransferOf("b"));
        await transfers.UnderLockAsync(() =>
        {
            transfers.All.AddRange([first, second]);
            return Task.CompletedTask;
        }, Token);
        var seen = new List<string>();
        transfers.Emitted += happened => seen.Add($"{happened.Kind}: {string.Join(", ", transfers.Published.Select(transfer => $"{transfer.Id} {transfer.State}"))}");

        async Task Change()
        {
            await transfers.ChangeAsync(second, second.Info with { State = TransferStatus.Paused }, TransferEventKind.StateChanged);
            transfers.All.Remove(first);
            await transfers.ForgetAsync(first);
        }
        await transfers.UnderLockAsync(() => together ? transfers.TogetherAsync(Change) : Change(), Token);

        // Changes made together are told of once all are made
        Assert.Equal([together ? "StateChanged: b Paused" : "StateChanged: a Queued, b Paused", "Removed: b Paused"], seen);
    }
}
