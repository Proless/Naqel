using System.Globalization;
using Naqel.Plugins;

namespace Naqel.Manager;

/// <summary>
/// Naqel as its plugins see it: its version, and its language, which the app sets from its settings.
/// </summary>
public sealed class AppEnvironment : IAppEnvironment
{
    private readonly Lock _lock = new();
    private (string Language, CultureInfo Culture) _current;

    /// <summary>
    /// Naqel of <paramref name="version"/>, speaking <paramref name="language"/>, as <see cref="SetLanguage"/> takes it.
    /// </summary>
    public AppEnvironment(string version, string? language = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(version);
        Version = version;
        _current = Resolve(language);
    }

    /// <inheritdoc />
    public string Version { get; }

    /// <inheritdoc />
    public string Language
    {
        get
        {
            lock (_lock)
            {
                return _current.Language;
            }
        }
    }

    /// <inheritdoc />
    public CultureInfo Culture
    {
        get
        {
            lock (_lock)
            {
                return _current.Culture;
            }
        }
    }

    /// <inheritdoc />
    public event Action? LanguageChanged;

    /// <summary>
    /// Sets the language: Naqel's setting, a tag such as <c>ar</c> or <c>de-AT</c>, or <c>null</c> for the system's UI
    /// culture, and English where the system has none or a tag names no culture.
    /// </summary>
    public void SetLanguage(string? language)
    {
        var resolved = Resolve(language);
        lock (_lock)
        {
            if (resolved.Language == _current.Language)
            {
                return;
            }
            _current = resolved;
        }
        LanguageChanged.Raise("LanguageChanged");
    }

    private static (string Language, CultureInfo Culture) Resolve(string? language)
    {
        foreach (var tag in new[] { language, CultureInfo.CurrentUICulture.Name })
        {
            if (string.IsNullOrEmpty(tag))
            {
                continue;
            }
            try
            {
                var culture = CultureInfo.GetCultureInfo(tag, predefinedOnly: true);
                return (culture.Name, culture);
            }
            catch (CultureNotFoundException)
            {
                // Not one the system knows: the next, or English
            }
        }
        return ("en", CultureInfo.GetCultureInfo("en"));
    }
}
