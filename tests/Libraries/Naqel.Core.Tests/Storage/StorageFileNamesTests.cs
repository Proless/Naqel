using System.Text;
using Naqel.Storage;

namespace Naqel.Core.Tests.Storage;

/// <summary>
/// The names of partial files and of files kept beside others: each partial file's is its own, known again for the file it
/// belongs to and no other, and both fit what file systems allow.
/// </summary>
public sealed class StorageFileNamesTests
{
    [Theory]
    [InlineData("film.mkv")]
    [InlineData("shows/one/film.mkv")]
    [InlineData("shows.d/film")]
    public void A_partial_file_is_beside_its_file_and_known_as_its_own(string path)
    {
        var partial = StorageFileNames.CreatePartial(path);

        Assert.StartsWith(path + ".", partial);
        Assert.EndsWith(StorageFileNames.PartialExtension, partial);
        Assert.True(StorageFileNames.IsPartial(partial));
        Assert.True(StorageFileNames.IsPartialOf(partial, path));
        Assert.NotEqual(partial, StorageFileNames.CreatePartial(path));
        Assert.False(StorageFileNames.IsPartial(path));
    }

    [Theory]
    [InlineData("film.mkv.0123abcd.naqel-part", true)]
    [InlineData("film.mkv.naqel-part", false)]
    [InlineData("film.mkv.0123abc.naqel-part", false)]
    [InlineData("film.mkv.0123abcg.naqel-part", false)]
    [InlineData("film.mkv.0123/bcd.naqel-part", false)]
    [InlineData("film.mkv.0123abcd.0123abcd.naqel-part", false)]
    [InlineData("other.mk.0123abcd.naqel-part", false)]
    [InlineData("film.mkv.0123abcd.naqel-parts", false)]
    [InlineData("sub/film.mkv.0123abcd.naqel-part", false)]
    public void Only_a_name_made_for_the_file_is_one_of_its_partial_files(string partial, bool expected)
    {
        Assert.Equal(expected, StorageFileNames.IsPartialOf(partial, "film.mkv"));
    }

    [Fact]
    public void Case_matters_only_where_the_storage_says_so()
    {
        Assert.False(StorageFileNames.IsPartialOf("FILM.mkv.0123abcd.naqel-part", "film.mkv"));
        Assert.True(StorageFileNames.IsPartialOf("FILM.mkv.0123abcd.naqel-part", "film.mkv", ignoreCase: true));
    }

    [Theory]
    [InlineData("report.pdf", 1, "report (1).pdf")]
    [InlineData("a.b/report.tar.gz", 12, "a.b/report.tar (12).gz")]
    [InlineData("a.b/report", 2, "a.b/report (2)")]
    [InlineData(".profile", 1, ".profile (1)")]
    public void A_number_goes_before_the_extension(string path, int number, string expected)
    {
        Assert.Equal(expected, StorageFileNames.WithNumber(path, number));
    }

    [Theory]
    [InlineData("x")]
    [InlineData("é")]
    [InlineData("한")]
    [InlineData("\U0001F600")]
    public void A_long_name_is_cut_at_a_whole_character_for_what_is_added(string character)
    {
        var size = Encoding.UTF8.GetByteCount(character);
        var name = string.Concat(Enumerable.Repeat(character, 251 / size)) + ".txt";
        var path = "folder/" + name;

        var partial = StorageFileNames.CreatePartial(path);
        var numbered = StorageFileNames.WithNumber(path, 12_345);

        foreach (var made in new[] { partial, numbered })
        {
            var bytes = Encoding.UTF8.GetByteCount(made.Substring("folder/".Length));
            Assert.InRange(bytes, 255 - size, 255);
            Assert.DoesNotContain('�', Encoding.UTF8.GetString(Encoding.UTF8.GetBytes(made)));
        }
        Assert.True(StorageFileNames.IsPartialOf(partial, path));
        Assert.EndsWith(character + " (12345).txt", numbered);
    }
}
