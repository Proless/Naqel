namespace Naqel.Manager.Tests;

/// <summary>
/// What a move within a location makes of the paths and links into it.
/// </summary>
public sealed class ItemMoveTests
{
    private static readonly ItemMove Move = new("media", "films/new", "old films/2026");

    [Theory]
    [InlineData("films/new", "old films/2026")]
    [InlineData("films/new/a/b.mkv", "old films/2026/a/b.mkv")]
    [InlineData("films/newer/b.mkv", "films/newer/b.mkv")]
    [InlineData("films", "films")]
    [InlineData("", "")]
    public void What_was_in_it_is_in_it_still(string path, string now) => Assert.Equal(now, Move.Of(path));

    [Theory]
    [InlineData("location://media/films/new/", "location://media/old%20films/2026/")]
    [InlineData("location://media/films/new/a%231.mkv", "location://media/old%20films/2026/a%231.mkv")]
    [InlineData("location://media/films/", "location://media/films/")]
    [InlineData("location://nas/films/new/", "location://nas/films/new/")]
    [InlineData("https://media/films/new/", "https://media/films/new/")]
    public void Links_into_it_follow(string link, string now) => Assert.Equal(new Uri(now), Move.Of(new Uri(link)));

    [Theory]
    [InlineData("films/new", "location://media/films/new/", "location://nas/old%20films/")]
    [InlineData("films/new", "location://media/films/new/a.mkv", "location://nas/old%20films/a.mkv")]
    [InlineData("films/new", "location://media/films/", "location://media/films/")]
    public void Links_into_it_follow_into_another_location(string from, string link, string now) =>
        Assert.Equal(new Uri(now), new ItemMove("media", from, "old films") { ToLocation = "nas" }.Of(new Uri(link)));

    [Fact]
    public void What_was_in_a_folder_can_be_at_the_top_of_another_location()
    {
        var move = new ItemMove("media", "films", "") { ToLocation = "nas" };

        Assert.Equal(("a.mkv", new Uri("location://nas/"), new Uri("location://nas/new/")), (move.Of("films/a.mkv"), move.Of(new Uri("location://media/films/")), move.Of(new Uri("location://media/films/new/"))));
    }

    [Theory]
    [InlineData("/srv/media/films/new/My film.mkv", "/srv/media/old films/2026/My film.mkv")]
    [InlineData(@"D:\media\films\new\My film.mkv", @"D:\media\old films\2026\My film.mkv")]
    [InlineData("https://dav.example.test/files/films/new/My%20film.mkv", "https://dav.example.test/files/old%20films/2026/My%20film.mkv")]
    [InlineData("somewhere else", "somewhere else")]
    [InlineData(null, null)]
    public void Where_it_is_shown_to_be_follows(string? shown, string? now) => Assert.Equal(now, Move.Shown(shown, "films/new/My film.mkv"));
}
