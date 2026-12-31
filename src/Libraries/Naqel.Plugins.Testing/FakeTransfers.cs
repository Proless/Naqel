using System.Globalization;

namespace Naqel.Plugins.Testing;

/// <summary>
/// The transfers in a test: those a test puts there and those the plugin adds, which stay in the queue.
/// </summary>
public sealed class FakeTransfers : ITransfers
{
    private readonly List<TransferInfo> _transfers = [];
    private readonly List<NewTransfer> _added = [];

    /// <inheritdoc />
    public IReadOnlyList<TransferInfo> All => [.. _transfers];

    /// <summary>What the plugin added, as it said it.</summary>
    public IReadOnlyList<NewTransfer> Added => [.. _added];

    /// <summary>
    /// Puts a transfer there, such as one the user added, or in the place of the one with its id, such as one that completed.
    /// </summary>
    public void Set(TransferInfo transfer)
    {
        ArgumentNullException.ThrowIfNull(transfer);
        var index = _transfers.FindIndex(known => known.Id == transfer.Id);
        if (index < 0)
        {
            _transfers.Add(transfer);
        }
        else
        {
            _transfers[index] = transfer;
        }
    }

    /// <inheritdoc />
    public Task<TransferInfo> AddAsync(NewTransfer transfer, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(transfer);
        cancellationToken.ThrowIfCancellationRequested();
        _added.Add(transfer);
        var info = new TransferInfo
        {
            Id = string.Create(CultureInfo.InvariantCulture, $"added-{_added.Count}"),
            Reference = transfer.Reference,
            Destination = transfer.Destination ?? new Uri("location://downloads/"),
            Engine = transfer.Resolver ?? "naqel",
            Resolver = transfer.Resolver ?? "naqel",
            Folder = transfer.Folder,
            GivenTitle = transfer.Title,
            Labels = transfer.Labels.ToHashSet(StringComparer.Ordinal),
            WriteMode = transfer.WriteMode ?? Naqel.Storage.WriteMode.KeepBoth
        };
        _transfers.Add(info);
        return Task.FromResult(info);
    }
}
