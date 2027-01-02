using System.Text.Json;
using Naqel.Contracts;
using Naqel.Manager;

namespace Naqel.Application;

/// <summary>
/// The user names and passwords in the links of the settings, such as <c>https://me:secret@example.com/</c> as the default
/// destination: only what transfers to them or reads from them gets them. Whoever asks for the settings gets the links without, told
/// which have one, and one that comes back as it was given keeps its own.
/// </summary>
internal static class SettingsPasswords
{
    /// <summary>The settings as they're given to whoever asks.</summary>
    public static NaqelSettings Hide(NaqelSettings settings) => settings with
    {
        DefaultDestination = settings.DefaultDestination == null ? null : LinkPasswords.Without(settings.DefaultDestination),
        DefaultDestinationHasPassword = settings.DefaultDestination is { } destination && LinkPasswords.HasOne(destination),
        Rules = [.. settings.Rules.Select(Hide)],
        PluginSources = [.. settings.PluginSources.Select(Hide)]
    };

    /// <summary>The settings someone made from those they were given, with what was hidden in the links that are still the same.</summary>
    public static NaqelSettings Restore(NaqelSettings settings, NaqelSettings kept) => settings with
    {
        DefaultDestination = Restore(settings.DefaultDestination, kept),
        DefaultDestinationHasPassword = false,
        Rules = Restore([.. settings.Rules.Select(rule => rule with { HasPassword = false })], kept.Rules, Hide, rule => rule.Destination.OriginalString, KeyOf, (rule, whole) => rule with { Destination = whole.Destination }),
        PluginSources = Restore([.. settings.PluginSources.Select(source => source with { HasPassword = false })], kept.PluginSources, Hide, source => source.Address?.Trim() ?? "", source => source.Name?.Trim() ?? "", (source, whole) => source with { Address = whole.Address })
    };

    /// <summary>A destination someone chose, which is the default one where it's the same link.</summary>
    public static Uri? Restore(Uri? destination, NaqelSettings kept) =>
        destination != null && kept.DefaultDestination is { } whole && LinkPasswords.HasOne(whole) && destination.OriginalString == LinkPasswords.Without(whole).OriginalString ? whole : destination;

    /// <summary>A rule by all it says but whether it's on.</summary>
    public static string KeyOf(DestinationRule rule) => JsonSerializer.Serialize(rule with { Enabled = true, HasPassword = false }, NaqelJson.Options);

    private static DestinationRule Hide(DestinationRule rule) => rule with { Destination = LinkPasswords.Without(rule.Destination), HasPassword = LinkPasswords.HasOne(rule.Destination) };

    private static PluginSource Hide(PluginSource source) => source with { Address = LinkPasswords.Without(source.Address), HasPassword = LinkPasswords.HasOne(source.Address) };

    // Several may have the same link with other passwords: each gets that of the one it still is by its key, and one that was changed
    // that of one no other is
    private static List<T> Restore<T>(IReadOnlyList<T> given, IReadOnlyList<T> kept, Func<T, T> hide, Func<T, string> linkOf, Func<T, string> keyOf, Func<T, T, T> with) where T : class
    {
        var hidden = kept.Select(each => (Whole: each, Link: linkOf(hide(each)), Key: keyOf(hide(each)))).Where(each => each.Link != linkOf(each.Whole)).ToList();
        var same = given.Select(each => hidden.FirstOrDefault(known => known.Link == linkOf(each) && known.Key == keyOf(each)).Whole).ToList();
        return [.. given.Select((each, index) =>
        {
            var whole = same[index] ?? hidden.Where(known => known.Link == linkOf(each)).OrderBy(known => same.Contains(known.Whole)).FirstOrDefault().Whole;
            return whole == null ? each : with(each, whole);
        })];
    }
}
