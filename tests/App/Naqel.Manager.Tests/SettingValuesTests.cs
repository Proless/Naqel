using Naqel.Plugins;

namespace Naqel.Manager.Tests;

/// <summary>
/// Which values a setting can have.
/// </summary>
public sealed class SettingValuesTests
{
    [Theory]
    [InlineData(false, "de", true)]
    [InlineData(false, "de,en", false)]
    [InlineData(false, "", false)]
    [InlineData(true, "de", true)]
    [InlineData(true, "de,en", true)]
    [InlineData(true, "", true)]
    [InlineData(true, "de,fr", false)]
    public void A_choice_is_one_of_its_choices_or_several_where_it_can_have_several(bool multiple, string value, bool fits)
    {
        var languages = new SettingDefinition("languages", "Languages", SettingKind.Choice) { Choices = ["de", "en"], Multiple = multiple };

        Assert.Equal(fits, SettingValues.Fits(languages, value));
    }

    [Fact]
    public void A_choice_that_doesnt_say_its_choices_takes_any()
    {
        Assert.True(SettingValues.Fits(new SettingDefinition("quality", "Quality", SettingKind.Choice), "1080p"));
    }
}
