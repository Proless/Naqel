using System.Globalization;

namespace Naqel.Plugins;

/// <summary>
/// Naqel as a plugin runs in it: its version, and the language it speaks, which can change while it runs.
/// </summary>
public interface IAppEnvironment
{
    /// <summary>
    /// Naqel's version, such as <c>0.1.5-preview</c>.
    /// </summary>
    string Version { get; }

    /// <summary>
    /// The language Naqel speaks, as a tag such as <c>en</c>, <c>ar</c> or <c>de-AT</c>: the one chosen in its settings,
    /// or, until one is, the system's, or English. What a plugin says to the user outside the web UI, such as in a
    /// notification, is in it; <see cref="IPluginContext.Localizer"/> picks the plugin's messages for it.
    /// </summary>
    string Language { get; }

    /// <summary>
    /// The culture of <see cref="Language"/>, for numbers and dates written in it.
    /// </summary>
    CultureInfo Culture { get; }

    /// <summary>
    /// Raised when <see cref="Language"/> changes, on whichever thread changed it.
    /// </summary>
    event Action? LanguageChanged;
}
