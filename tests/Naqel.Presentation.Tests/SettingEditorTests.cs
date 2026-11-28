using Naqel.Plugins;

namespace Naqel.Presentation.Tests;

/// <summary>
/// When a setting's input can be kept as it is, which decides whether the forms that hold it can be saved.
/// </summary>
public sealed class SettingEditorTests
{
    [Fact]
    public void A_required_setting_needs_a_value_and_a_number_needs_a_number()
    {
        var name = new SettingEditorViewModel(new SettingDefinition("name", "Name", SettingKind.Text) { Required = true }, value: null);
        Assert.False(name.IsValid);
        name.Value = "  ";
        Assert.False(name.IsValid);
        name.Value = "music";
        Assert.True(name.IsValid);
        Assert.True(name.IsChanged);

        var port = new SettingEditorViewModel(new SettingDefinition("port", "Port", SettingKind.Number), value: "21");
        Assert.True(port.IsValid);
        Assert.False(port.IsChanged);
        port.Value = "twenty-one";
        Assert.False(port.IsValid);
        port.Value = "";
        Assert.True(port.IsValid);
    }

    [Fact]
    public void A_required_secret_already_kept_can_be_left_empty()
    {
        var kept = new SettingEditorViewModel(new SettingDefinition("token", "Token", SettingKind.Secret) { Required = true }, value: null, isSet: true);
        Assert.True(kept.IsValid);
        Assert.False(kept.IsChanged);

        var missing = new SettingEditorViewModel(new SettingDefinition("token", "Token", SettingKind.Secret) { Required = true }, value: null);
        Assert.False(missing.IsValid);
        missing.Value = "t0ken";
        Assert.True(missing.IsValid);
        Assert.True(missing.IsChanged);
    }
}
