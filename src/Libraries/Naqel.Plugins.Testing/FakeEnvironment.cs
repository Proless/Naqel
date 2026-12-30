using System.Globalization;

namespace Naqel.Plugins.Testing;

/// <summary>
/// Naqel's version and language in a test: 1.0.0 in English, until the test changes them.
/// </summary>
public sealed class FakeEnvironment : IAppEnvironment
{
    /// <inheritdoc />
    public event Action? LanguageChanged;

    /// <summary>Naqel's version.</summary>
    public string Version { get; set; } = "1.0.0";

    /// <summary>The language Naqel speaks, such as <c>de</c>; setting it is the user changing it.</summary>
    public string Language
    {
        get;
        set
        {
            Culture = CultureInfo.GetCultureInfo(value);
            field = value;
            LanguageChanged?.Invoke();
        }
    } = "en";

    /// <inheritdoc />
    public CultureInfo Culture { get; private set; } = CultureInfo.GetCultureInfo("en");
}
