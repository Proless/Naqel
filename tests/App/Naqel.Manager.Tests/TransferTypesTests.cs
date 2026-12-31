using Naqel.Plugins;

namespace Naqel.Manager.Tests;

/// <summary>
/// What type a transfer is, by its two ends.
/// </summary>
public sealed class TransferTypesTests
{
    [Theory]
    [InlineData("https://example.test/a.iso", "location://downloads/", "naqel", false, TransferType.Download)]
    [InlineData("magnet:?xt=urn:btih:abc", "file:///home/me/Downloads/", "bittorrent", false, TransferType.Download)]
    [InlineData("location://media/a.mkv", "https://dav.example.test/films/", "naqel", false, TransferType.Upload)]
    [InlineData("file:///home/me/a.pdf", "sftp://nas/backup/", "naqel", false, TransferType.Upload)]
    [InlineData("location://media/a.mkv", "location://backup/", "naqel", false, TransferType.Copy)]
    [InlineData("file:///home/me/a.pdf", "location://nas/", "naqel", false, TransferType.Copy)]
    [InlineData("https://a.example.test/x", "https://b.example.test/y/", "naqel", false, TransferType.Copy)]
    [InlineData("location://media/a.mkv", "location://backup/", "naqel", true, TransferType.Move)]
    // Another engine gets the content from its network, even from a torrent file in a location
    [InlineData("location://downloads/film.torrent", "location://downloads/", "bittorrent", false, TransferType.Download)]
    // The user's device sends its files, wherever they go
    [InlineData("location://device-0123456789ab/a.mkv", "location://backup/", "naqel", false, TransferType.Upload)]
    [InlineData("location://device-0123456789ab/a.torrent", "location://backup/", "bittorrent", false, TransferType.Download)]
    [InlineData("location://device-backup/a.mkv", "location://backup/", "naqel", false, TransferType.Copy)]
    [InlineData("location://device-my-old-disk/a.mkv", "location://backup/", "naqel", false, TransferType.Copy)]
    public void A_transfer_is_what_its_two_ends_make_it(string source, string destination, string resolver, bool move, TransferType type) =>
        Assert.Equal(type, new TransferInfo { Id = "1", Source = new Uri(source), Destination = new Uri(destination), Engine = resolver, Resolver = resolver, Move = move }.Type);
}
