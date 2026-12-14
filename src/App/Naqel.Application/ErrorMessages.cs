using System.Globalization;
using System.Text.RegularExpressions;
using Naqel.Contracts;

namespace Naqel.Application;

/// <summary>
/// The English message templates of the errors Naqel's operations throw, by key. The web UI translates each
/// from its catalogs' <c>server.&lt;key&gt;</c>, which <c>ErrorMessagesTests</c> keeps identical to these in English.
/// They're ICU MessageFormat, using plain arguments and English plurals only.
/// </summary>
internal static partial class ErrorMessages
{
    public static readonly IReadOnlyDictionary<string, string> Templates = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["events.fellBehind"] = "The events weren't read fast enough; list what's shown again and subscribe anew",
        ["questions.notWaiting"] = "The question {id} isn't waiting",
        ["jobs.notFound"] = "There's no transfer {id}",
        ["jobs.destinationNotAbsolute"] = "{destination} isn't an absolute destination",
        ["jobs.noSuchLocation"] = "There's no location {name}",
        ["jobs.locationsOnly"] = "This Naqel saves only to its locations, not to {destination}",
        ["jobs.linkNotAbsolute"] = "A transfer needs an absolute link",
        ["jobs.noDestination"] = "The transfer has no destination, and there's no default location",
        ["jobs.nothingUploads"] = "Nothing can save to {destination}: no plugin uploads to {scheme} links",
        ["locations.noKind"] = "No plugin offers storage of the kind {kind}",
        ["locations.notAPath"] = "{path} isn't a path in a location",
        ["locations.storageFailed"] = "The storage couldn't be made: {reason}",
        ["locations.notFound"] = "There's no location {name}",
        ["locations.exists"] = "There's a location {name} already",
        ["locations.unavailable"] = "The location {name} isn't available: {problem}",
        ["plugins.notLoaded"] = "The plugin {id} isn't loaded",
        ["plugins.notInstalled"] = "The plugin {id} isn't installed",
        ["plugins.notTurnedOff"] = "The plugin {id} isn't turned off",
        ["plugins.otherContract"] = "It's built for version {built} of the plugin contracts, which this Naqel, with version {current}, doesn't support",
        ["plugins.builtIn"] = "{id} is built into Naqel",
        ["plugins.noSetting"] = "The plugin {id} has no setting {key}",
        ["plugins.inUse"] =
            "{name} is used by {count, plural, one {a running transfer} other {# running transfers}} ({links}). Pause them or wait until they finish, then try again.",
        ["settings.needed"] = "{title} is needed",
        ["settings.unknown"] = "There's no setting {key}",
        ["settings.number"] = "{title} needs a number",
        ["settings.boolean"] = "{title} is true or false",
        ["settings.choice"] = "{title} is one of {choices}",
        ["settings.maxActiveJobs"] = "At least one transfer needs to be able to run",
        ["settings.connections"] = "A transfer needs at least one connection",
        ["settings.negativeLimit"] = "A limit can't be negative",
        ["settings.emptySource"] = "A plugin source needs an address",
        ["settings.unnamedSource"] = "A plugin source needs a name",
        ["settings.builtInSource"] = "The plugins that come with Naqel aren't one of the plugin sources to set",
        ["settings.sameSource"] = "{address} is a plugin source already",
        ["settings.design"] = "A design is named by lowercase letters, digits and hyphens, starting with a letter",
        ["settings.scheme"] = "The scheme is System, Light or Dark",
        ["settings.language"] = "A language is a language tag, such as en or ar, or none for the browser's",
    };

    /// <summary>Creates an error with its message key, its arguments and its English message.</summary>
    public static NaqelException Create(NaqelErrorCode code, string key, params (string Name, object? Value)[] arguments) =>
        Create(code, key, null, arguments);

    /// <summary>Creates an error with its message key, its arguments and its English message, caused by <paramref name="inner"/>.</summary>
    public static NaqelException Create(NaqelErrorCode code, string key, Exception? inner, params (string Name, object? Value)[] arguments)
    {
        var values = arguments.ToDictionary(
            argument => argument.Name,
            argument => Convert.ToString(argument.Value, CultureInfo.InvariantCulture) ?? "",
            StringComparer.Ordinal);
        return new NaqelException(code, Format(Templates[key], values), inner) { Key = key, Arguments = values };
    }

    /// <summary>Formats an English template: plain arguments, and plurals by English rules (one, or other).</summary>
    public static string Format(string template, IReadOnlyDictionary<string, string> values)
    {
        var plurals = Plural().Replace(template, match =>
        {
            var value = values.GetValueOrDefault(match.Groups["name"].Value, "");
            var form = value == "1" && match.Groups["one"].Success ? match.Groups["one"].Value : match.Groups["other"].Value;
            return form.Replace("#", value, StringComparison.Ordinal);
        });
        return Argument().Replace(plurals, match => values.TryGetValue(match.Groups["name"].Value, out var value) ? value : match.Value);
    }

    [GeneratedRegex(@"\{(?<name>\w+), plural,(?: one \{(?<one>[^{}]*)\})? other \{(?<other>[^{}]*)\}\}", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Plural();

    [GeneratedRegex(@"\{(?<name>\w+)\}", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Argument();
}
