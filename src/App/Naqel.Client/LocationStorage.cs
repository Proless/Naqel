using System.Runtime.CompilerServices;
using Naqel.Contracts;
using Naqel.Http;
using Naqel.Storage;

namespace Naqel.Client;

/// <summary>
/// One of the server's locations as a storage: its folders as the server lists them, and its files read over HTTP, several
/// parts at once and on from where a read broke off, as long as they're the same. It writes nothing.
/// </summary>
/// <param name="name">The location's name</param>
/// <param name="locations">The server's locations</param>
/// <param name="transport">Sends the requests for files, with the client's key</param>
internal sealed class LocationStorage(string name, ILocationOperations locations, HttpTransport transport) : IStorage
{
    public StorageCapabilities Capabilities { get; } = new();

    public async Task<StorageItem?> GetAsync(string path, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (path.Length == 0)
        {
            return new StorageItem("", "", IsFolder: true);
        }
        try
        {
            var folder = path[..Math.Max(path.LastIndexOf('/'), 0)];
            return (await BrowseAsync(folder, cancellationToken).ConfigureAwait(false)).FirstOrDefault(item => item.Path == path);
        }
        catch (TransferException ex) when (ex.Kind == TransferErrorKind.NotFound)
        {
            return null;
        }
    }

    public async IAsyncEnumerable<StorageItem> ListAsync(string folder, bool recursive, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var folders = new Queue<string>([folder]);
        while (folders.TryDequeue(out var next))
        {
            foreach (var item in await BrowseAsync(next, cancellationToken).ConfigureAwait(false))
            {
                if (item.IsFolder && recursive)
                {
                    folders.Enqueue(item.Path);
                }
                yield return item;
            }
        }
    }

    public ITransferSource OpenRead(StorageItem file)
    {
        ArgumentNullException.ThrowIfNull(file);
        var content = new Uri(transport.Client.BaseAddress!, $"locations/{ServerApi.Segment(name)}/content?path={ServerApi.Value(file.Path)}");
        return transport.Get(content, new HttpSourceOptions { Name = file.Name });
    }

    public ITransferTarget OpenWrite(string path, WriteMode mode, SourceInfo? info) =>
        throw new TransferException("Nothing can be saved to a server's location through its storage", TransferErrorKind.Unsupported, side: TransferSide.Target);

    private async Task<IReadOnlyList<StorageItem>> BrowseAsync(string folder, CancellationToken cancellationToken)
    {
        try
        {
            var items = await locations.BrowseAsync(name, folder, cancellationToken).ConfigureAwait(false);
            return [.. items.Select(item => new StorageItem(item.Path, item.Name, item.IsFolder) { Size = item.Size, Modified = item.Modified })];
        }
        catch (NaqelException ex)
        {
            var kind = ex.Code switch
            {
                NaqelErrorCode.NotFound => TransferErrorKind.NotFound,
                NaqelErrorCode.Unauthorized => TransferErrorKind.Unauthorized,
                NaqelErrorCode.NotSupported or NaqelErrorCode.InvalidArgument => TransferErrorKind.Unsupported,
                // The server isn't reached, or doesn't reach the location's storage itself now
                _ => TransferErrorKind.Network
            };
            throw new TransferException(ex.Message, kind, isTransient: kind == TransferErrorKind.Network, TransferSide.Source, innerException: ex);
        }
    }
}
