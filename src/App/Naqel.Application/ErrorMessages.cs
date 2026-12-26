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
        ["events.fellBehind"] = "The connection fell behind. Reload the page.",
        ["prompts.notWaiting"] = "Prompt {id} no longer needs a response",
        ["prompts.noButton"] = "Prompt {id} has no button {button}",
        ["jobs.notFound"] = "Transfer {id} doesn't exist",
        ["jobs.destinationNotAbsolute"] = "{destination} isn't a valid destination",
        ["jobs.noSuchLocation"] = "Location {name} doesn't exist",
        ["jobs.locationsOnly"] = "This server saves only to its locations, not to {destination}",
        ["jobs.linkNotAbsolute"] = "Enter a full link, such as https://…",
        ["jobs.noDestination"] = "Choose a destination, or set a default location",
        ["jobs.folder"] = "“{folder}” isn't a folder in the destination",
        ["jobs.writeMode"] = "When a file is there already, a transfer keeps both, replaces it or fails",
        ["jobs.noSuchResolver"] = "Resolver {resolver} isn't available",
        ["jobs.resolverDoesntTake"] = "{resolver} doesn't take {link}",
        ["jobs.fileName"] = "{name} isn't a valid file name",
        ["jobs.fileNotTaken"] = "Nothing can open {name}. Install a plugin for such files, then try again",
        ["jobs.fileTooBig"] = "{name} is larger than {most} MB",
        ["jobs.nothingUploads"] = "Can't save to {destination}: uploading to {scheme} links isn't supported",
        ["locations.noKind"] = "{kind} storage isn't available. Install a plugin that provides it",
        ["locations.notAPath"] = "{path} isn't a valid path",
        ["locations.storageFailed"] = "Couldn't set up the storage: {reason}",
        ["resolvers.tooManyLinks"] = "Maximum of {most} links at once",
        ["locations.notFound"] = "Location {name} doesn't exist",
        ["locations.noTitle"] = "A location needs a name",
        ["locations.exists"] = "A location named {name} already exists",
        ["locations.unavailable"] = "Location {name} is unavailable: {problem}",
        ["locations.missing"] = "{backend} isn't mounted, so location {name} can't be used",
        ["locations.silent"] = "{backend} doesn't answer, so location {name} can't be used",
        ["locations.readFailed"] = "Couldn't read the location: {reason}",
        ["locations.writeFailed"] = "The location can be read, but not written: {reason}",
        ["locations.testTimedOut"] = "The location didn't answer within {seconds} seconds",
        ["locations.detailsFailed"] = "Couldn't get the location's details: {reason}",
        ["locations.cantMove"] = "Files in location {name} can't be moved or renamed",
        ["locations.cantDelete"] = "Files in location {name} can't be deleted",
        ["locations.cantCreateFolders"] = "Location {name} can't have empty folders",
        ["locations.pathNotFound"] = "{path} not found in location {name}",
        ["locations.pathExists"] = "{path} already exists",
        ["locations.intoItself"] = "{path} can't be moved into itself",
        ["locations.notInTrash"] = "It isn't in the trash anymore",
        ["locations.failed"] = "The operation failed: {reason}",
        ["locations.inUse"] = "{name} is used by {count, plural, one {a transfer} other {# transfers}} not yet completed ({transfers}). Wait until they finish, or remove them, then try again.",
        ["locations.shared"] = "{name} is still being seeded ({transfers}). Pause or remove the transfer first, then try again.",
        ["plugins.notLoaded"] = "Plugin {id} isn't loaded",
        ["plugins.notInstalled"] = "Plugin {id} isn't installed",
        ["plugins.notTurnedOff"] = "Plugin {id} isn't disabled",
        ["plugins.otherContract"] = "Incompatible with this version of Naqel (needs plugin API {built}, supported {current})",
        ["plugins.builtIn"] = "{id} is built in",
        ["plugins.noSetting"] = "Plugin {id} has no setting {key}",
        ["plugins.noEntryKind"] = "Plugin {id} keeps no list of {kind}",
        ["plugins.noEntry"] = "{entry} isn't in the lists of plugin {id}",
        ["plugins.entryName"] = "Enter a name",
        ["plugins.entryRefused"] = "Not saved: {reason}",
        ["plugins.settingsRefused"] = "Not saved: {reason}",
        ["plugins.noAction"] = "Plugin {id} has no action {action}",
        ["plugins.actionFailed"] = "Failed: {reason}",
        ["plugins.noPage"] = "Plugin {id} has no page {page}",
        ["plugins.pageFailed"] = "Failed: {reason}",
        ["plugins.inUse"] =
            "{name} is used by {count, plural, one {a running transfer} other {# running transfers}} ({links}). Pause them or wait until they finish, then try again.",
        ["settings.needed"] = "{title} is required",
        ["settings.unknown"] = "Unknown setting {key}",
        ["settings.number"] = "{title} must be a number",
        ["settings.boolean"] = "{title} must be on or off",
        ["settings.choice"] = "{title} must be one of {choices}",
        ["settings.maxActiveJobs"] = "At least one transfer must be allowed to run",
        ["settings.connections"] = "Each transfer needs at least one connection",
        ["settings.negativeLimit"] = "A limit can't be negative",
        ["settings.emptySource"] = "Enter an address for each plugin source",
        ["settings.unnamedSource"] = "Enter a name for each plugin source",
        ["settings.builtInSource"] = "The built-in plugin source can't be changed",
        ["settings.sameSource"] = "{address} is already a plugin source",
        ["settings.ruleFolder"] = "{folder} isn't a folder in a location",
        ["settings.ruleName"] = "A folder can't have {name}",
        ["settings.ruleSite"] = "{site} isn't a site, such as example.com",
        ["settings.ruleType"] = "Unknown file type",
        ["settings.resolverOrder"] = "Each resolver has one place in the order",
        ["settings.scheme"] = "The color mode must be System, Light or Dark",
        ["settings.writeMode"] = "When a file is there already, a transfer keeps both, replaces it or fails",
        ["settings.language"] = "Unknown language",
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
