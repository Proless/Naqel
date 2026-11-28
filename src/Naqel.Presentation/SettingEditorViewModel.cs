using System.Globalization;
using System.Reactive.Linq;
using Naqel.Plugins;
using ReactiveUI.Reactive;
using ReactiveUI.SourceGenerators;

namespace Naqel.Presentation;

/// <summary>
/// One setting a plugin describes, as an input: text, a secret, a number, a switch or a choice. The views pick the
/// input by <see cref="Kind"/>, so a plugin's settings need no UI code of their own.
/// </summary>
public sealed partial class SettingEditorViewModel : ReactiveObject
{
    private readonly IDesktopServices? _browse;
    private readonly string? _original;
    private readonly IObservable<bool> _canBrowse;

    /// <summary>
    /// An input for <paramref name="definition"/>, with its value as it is.
    /// </summary>
    /// <param name="definition">The setting</param>
    /// <param name="value">Its value; for a secret, <c>null</c></param>
    /// <param name="isSet">Whether it's set, for a secret that isn't shown</param>
    /// <param name="browse">Offers picking a folder for the value, or <c>null</c></param>
    public SettingEditorViewModel(SettingDefinition definition, string? value, bool isSet = false, IDesktopServices? browse = null)
    {
        Definition = definition ?? throw new ArgumentNullException(nameof(definition));
        _browse = browse;
        _original = value;
        _canBrowse = Observable.Return(browse != null);
        Value = value ?? (definition.Kind == SettingKind.Secret ? null : definition.Default);
        IsSet = isSet;
    }

    /// <summary>The setting.</summary>
    public SettingDefinition Definition { get; }

    /// <summary>The kind of input.</summary>
    public SettingKind Kind => Definition.Kind;

    /// <summary>Whether it's typed as text, or as a number.</summary>
    public bool IsText => Kind is SettingKind.Text or SettingKind.Number;

    /// <summary>Whether it's typed hidden.</summary>
    public bool IsSecret => Kind == SettingKind.Secret;

    /// <summary>Whether it's a switch.</summary>
    public bool IsBoolean => Kind == SettingKind.Boolean;

    /// <summary>Whether it's one of its choices.</summary>
    public bool IsChoice => Kind == SettingKind.Choice;

    /// <summary>What the input is called, with a mark when it's needed.</summary>
    public string Title => Definition.Required ? Definition.Title + " *" : Definition.Title;

    /// <summary>What the setting is for, or <c>null</c>.</summary>
    public string? Description => Definition.Description;

    /// <summary>The choices, for a choice.</summary>
    public IReadOnlyList<string> Choices => Definition.Choices;

    /// <summary>Whether the value can be a folder picked from this computer.</summary>
    public bool CanBrowse => _browse != null;

    /// <summary>For a secret: whether a value is kept, though it isn't shown.</summary>
    public bool IsSet { get; }

    /// <summary>A hint for a secret's input: whether leaving it empty keeps what's kept.</summary>
    public string? Placeholder => Kind == SettingKind.Secret && IsSet ? "Kept; type to replace" : Definition.Default;

    /// <summary>The value as typed.</summary>
    [Reactive(nameof(IsOn), nameof(IsChanged), nameof(IsValid), nameof(Result))]
    public partial string? Value { get; set; }

    /// <summary>The value of a switch.</summary>
    public bool IsOn
    {
        get => Value == "true";
        set => Value = value ? "true" : "false";
    }

    /// <summary>
    /// Whether the user changed it. A secret left empty is unchanged, so what's kept stays.
    /// </summary>
    public bool IsChanged => Kind == SettingKind.Secret ? !string.IsNullOrEmpty(Value) : Value != (_original ?? Definition.Default);

    /// <summary>
    /// Whether it can be kept as it is: a required setting has a value, or a secret one kept, and a number is a number.
    /// </summary>
    public bool IsValid =>
        string.IsNullOrWhiteSpace(Value)
            ? !Definition.Required || (Kind == SettingKind.Secret && IsSet)
            : Kind != SettingKind.Number || decimal.TryParse(Value, NumberStyles.Number, CultureInfo.CurrentCulture, out _);

    /// <summary>The value to keep: empty means none.</summary>
    public string? Result => string.IsNullOrEmpty(Value) ? null : Value;

    [ReactiveCommand(CanExecute = nameof(_canBrowse))]
    private async Task BrowseAsync()
    {
        if (_browse != null && await _browse.PickFolderAsync(Definition.Title).ConfigureAwait(true) is { } folder)
        {
            Value = folder;
        }
    }
}
