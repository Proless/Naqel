using System.Text.Json;
using Naqel.Plugins;

namespace Naqel.Plugin.YtDlp.Tests;

/// <summary>
/// Presets: Naqel's own, the user's from the entries they set up, what an entry can't be, and the names they give files.
/// </summary>
public sealed class PresetTests
{
    private readonly Localizer _localizer = new();

    [Fact]
    public void Naqels_own_can_all_be_downloaded_with()
    {
        Assert.Equal(["music", "anywhere", "archive"], Preset.BuiltIn.Select(preset => preset.Id));
        foreach (var preset in Preset.BuiltIn)
        {
            Assert.NotEmpty(DownloadChoices.Of(preset.Quality, new Dictionary<string, string>(), preset).Arguments);
            VideoName.Check(preset.Name, _localizer);
            // As the engine keeps it with a job
            var kept = JsonSerializer.Deserialize<Preset>(JsonSerializer.Serialize(preset))!;
            Assert.Equal(DownloadChoices.Of(preset.Quality, new Dictionary<string, string>(), preset).Arguments, DownloadChoices.Of(kept.Quality, new Dictionary<string, string>(), kept).Arguments);
            Assert.Equal((preset.Id, preset.Title, preset.Name), (kept.Id, kept.Title, kept.Name));
        }
    }

    [Fact]
    public void An_entry_as_its_first_set_up_is_a_preset_with_a_cover_details_and_chapters()
    {
        var values = Preset.Kind.Settings.Where(setting => setting.Default != null).ToDictionary(setting => setting.Key, setting => setting.Default!);

        Preset.Check(values, _localizer);
        var preset = Preset.Of(new PluginEntry("7", "Mine", values));

        Assert.Equal(("7", "Mine", Preset.AsSetting, Preset.AnyCodec, "auto", "original"), (preset.Id, preset.Title, preset.Quality, preset.Codec, preset.Container, preset.AudioFile));
        Assert.Equal((true, true, true, false, false, Preset.KeepSegments, VideoName.Default), (preset.Cover, preset.Details, preset.Chapters, preset.StandardRange, preset.IsDefault, preset.Segments, preset.Name));
        // Every codec is known where the smallest is wanted, too
        Assert.All(Preset.Codecs.Where(codec => codec != Preset.AnyCodec), codec => Assert.Contains("[vcodec", DownloadChoices.Of("480p", new Dictionary<string, string>(), preset with { Codec = codec }).Format, StringComparison.Ordinal));
        // Every choice can be made
        Assert.All(Preset.Kind.Settings.Where(setting => setting.Kind == SettingKind.Choice), setting => Assert.All(setting.Choices, choice =>
            Preset.Check(new Dictionary<string, string>(values) { [setting.Key] = choice }, _localizer)));
    }

    [Theory]
    [InlineData("subtitles", "en, de;fr", null)]
    [InlineData("subtitles", "all", null)]
    [InlineData("subtitles", "en,.*", ".* isn't a language's code, such as en")]
    [InlineData("name", "{channel}/{date} - {title}", null)]
    [InlineData("name", "100% {title}", null)]
    [InlineData("name", "{number}", null)]
    [InlineData("name", "{title} {year}", "A file name can't have {year}")]
    [InlineData("name", "{title}/{channel}", "Every video would have the same name: add its title, number or id")]
    [InlineData("name", "video", "Every video would have the same name: add its title, number or id")]
    [InlineData("name", "../{title}", "../{title} isn't a name in the folder it's saved in")]
    [InlineData("name", "/etc/{title}", "/etc/{title} isn't a name in the folder it's saved in")]
    [InlineData("name", @"..\{title}", @"..\{title} isn't a name in the folder it's saved in")]
    [InlineData("name", "{channel}/ /{title}", "{channel}/ /{title} isn't a name in the folder it's saved in")]
    public void An_entrys_languages_and_name_are_checked(string key, string value, string? problem)
    {
        var refused = Record.Exception(() => Preset.Check(new Dictionary<string, string> { [key] = value }, _localizer));

        Assert.Equal(problem, refused?.Message);
        Assert.True(refused is null or ArgumentException);
    }

    [Theory]
    [InlineData("{title}", "AC_DC_ _What__.mp4")]
    [InlineData("{channel}/{title}", "Some.one/AC_DC_ _What__.mp4")]
    [InlineData("{date} {title} [{id}]", "2024-01-31 AC_DC_ _What__ [a_b].mp4")]
    [InlineData("{site}: {id}", "video.test_ a_b.mp4")]
    // What isn't known goes with what's around it, a folder too, but there's always a name
    [InlineData("{number} - {title}", "AC_DC_ _What__.mp4")]
    [InlineData("{title} ({number})", "AC_DC_ _What__.mp4")]
    [InlineData("{artist}/{title}", "AC_DC_ _What__.mp4")]
    [InlineData("{number}", "a_b.mp4")]
    [InlineData("{title} [{id}]", null)]
    public void A_name_is_filled_in_with_what_every_system_takes(string name, string? path)
    {
        var video = new Dictionary<string, string> { ["title"] = "AC/DC: \"What?\"", ["channel"] = ".Some.one.", ["date"] = "2024-01-31", ["site"] = "video.test", ["id"] = "a|b" };

        Assert.Equal(path, VideoName.PathOf(name, video.GetValueOrDefault, ".mp4"));
    }

    [Theory]
    [InlineData("..", "x.mkv")]
    [InlineData("nul", "_nul.mkv")]
    [InlineData("COM1.backup", "_COM1.backup.mkv")]
    [InlineData("a\tb", "a_b.mkv")]
    public void A_title_that_would_be_something_else_to_a_system_is_only_a_name(string title, string path) =>
        Assert.Equal(path, VideoName.PathOf("{title}", new Dictionary<string, string> { ["title"] = title, ["id"] = "x" }.GetValueOrDefault, ".mkv"));

    [Fact]
    public void A_long_title_is_cut_between_characters()
    {
        var path = VideoName.PathOf("{title}", new Dictionary<string, string> { ["title"] = "a" + string.Concat(Enumerable.Repeat("😀", 100)) }.GetValueOrDefault, ".mp4")!;

        Assert.Equal("a" + string.Concat(Enumerable.Repeat("😀", 54)) + ".mp4", path);
    }
}
