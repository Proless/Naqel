using Naqel.Plugins;

namespace Naqel.Manager.Tests;

/// <summary>
/// A plugin's settings read as what they are.
/// </summary>
public class PluginSettingsExtensionsTests
{
    [Theory]
    [InlineData("true", true)]
    [InlineData("false", false)]
    [InlineData("", null)]
    [InlineData("1", null)]
    [InlineData(null, null)]
    public void A_switch_is_on_off_or_not_set(string? value, bool? expected) => Assert.Equal(expected, new One(value).GetBoolean("key"));

    [Theory]
    [InlineData("6881", 6881.0)]
    [InlineData("1.5", 1.5)]
    [InlineData("-2", -2.0)]
    [InlineData("1,5", null)]
    [InlineData("NaN", null)]
    [InlineData("1e999", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void A_number_reads_the_same_in_every_language(string? value, double? expected)
    {
        var before = Thread.CurrentThread.CurrentCulture;
        Thread.CurrentThread.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo("de-DE");
        try
        {
            Assert.Equal(expected, new One(value).GetNumber("key"));
        }
        finally
        {
            Thread.CurrentThread.CurrentCulture = before;
        }
    }

    [Fact]
    public void Lines_come_without_empty_ones_and_the_spaces_around_them()
    {
        Assert.Equal(["a.test", "b c"], new One("a.test\r\n\n   \n  b c ").GetLines("key"));
        Assert.Empty(new One(null).GetLines("key"));
    }

    private sealed class One(string? value) : IPluginSettings
    {
        public event Action<string>? Changed
        {
            add { }
            remove { }
        }

        public string? GetValue(string key) => key == "key" ? value : null;
    }
}
