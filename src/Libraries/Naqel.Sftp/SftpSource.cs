using System;
using System.Threading;
using System.Threading.Tasks;

namespace Naqel.Sftp;

/// <summary>
/// Reads a file of an <see cref="SftpStorage"/>, from any offset, so a read can continue and be split into parts.
/// </summary>
internal sealed class SftpSource(SftpStorage storage, string path, string name) : ITransferSource
{
    public async Task<SourceInfo> GetInfoAsync(CancellationToken cancellationToken)
    {
        using var lease = await storage.LeaseAsync(cancellationToken).ConfigureAwait(false);
        return Describe(await FindAsync(lease.Connection, cancellationToken).ConfigureAwait(false));
    }

    public async Task<SourceRead> OpenReadAsync(ReadRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var lease = await storage.LeaseAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var info = Describe(await FindAsync(lease.Connection, cancellationToken).ConfigureAwait(false));
            if (request.IfVersion != null && request.IfVersion != info.Version)
            {
                throw new TransferException("The file changed", TransferErrorKind.SourceChanged, side: TransferSide.Source);
            }
            var content = await lease.Connection.OpenReadAsync(storage.FullPath(path), request.Range.Start, cancellationToken).ConfigureAwait(false);
            return new SourceRead(new LeasedStream(content, request.Range.Length, lease), info);
        }
        catch
        {
            lease.Dispose();
            throw;
        }
    }

    private async Task<SftpEntry> FindAsync(ISftpConnection connection, CancellationToken cancellationToken) =>
        await connection.GetAsync(storage.FullPath(path), cancellationToken).ConfigureAwait(false) is { IsFolder: false } entry
            ? entry
            : throw new TransferException($"There's no file '{path}' in {storage.Describe()}", TransferErrorKind.NotFound, side: TransferSide.Source);

    private SourceInfo Describe(SftpEntry entry) => new()
    {
        Length = entry.Size,
        SupportsRanges = true,
        IsRepeatable = true,
        Identity = storage.Describe().TrimEnd('/') + "/" + path,
        Version = SftpStorage.VersionOf(entry),
        Name = name,
        LastModified = entry.Modified
    };
}
