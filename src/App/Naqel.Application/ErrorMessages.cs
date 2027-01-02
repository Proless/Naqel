using System.Globalization;
using System.Text.RegularExpressions;
using Naqel.Contracts;
using Naqel.Manager;

namespace Naqel.Application;

/// <summary>
/// The English message templates of the errors Naqel's operations throw, by key. The web UI translates each
/// from its catalogs' <c>server.&lt;key&gt;</c>, which <c>ErrorMessagesTests</c> keeps identical to these in English.
/// They're ICU MessageFormat, using plain arguments and English plurals only.
/// </summary>
internal static partial class ErrorMessages
{
    public static readonly IReadOnlyDictionary<string, string> Templates = new Dictionary<string, string>(PluginProblem.Templates, StringComparer.Ordinal)
    {
        ["events.fellBehind"] = "Connection out of sync. Reload the page.",
        ["prompts.notWaiting"] = "Prompt {id} no longer needs a response",
        ["prompts.noButton"] = "Prompt {id} has no button {button}",
        ["accounts.signInCanceled"] = "Sign-in was canceled",
        ["transfers.notFound"] = "Transfer {id} doesn't exist",
        ["transfers.destinationNotAbsolute"] = "{destination} isn't a valid destination",
        ["transfers.noSuchLocation"] = "Location {name} doesn't exist",
        ["transfers.locationsOnly"] = "Can't save to {destination}: this server only saves to its locations",
        ["transfers.linkNotAbsolute"] = "Enter a full link, such as https://…",
        ["transfers.noDestination"] = "Choose a destination, or set a default location",
        ["transfers.folder"] = "“{folder}” isn't a valid folder in the destination",
        ["transfers.writeMode"] = "Invalid option for existing files",
        ["transfers.noSuchResolver"] = "Resolver {resolver} isn't available",
        ["transfers.resolverDoesntTake"] = "{resolver} doesn't support {link}",
        ["transfers.fileName"] = "{name} isn't a valid file name",
        ["transfers.fileNotTaken"] = "Unsupported file type: {name}. Install a plugin that supports it, then try again",
        ["transfers.fileTooBig"] = "{name} is larger than {most} MB",
        ["transfers.cannotSaveThere"] = "{resolver} can't save to this destination. Choose a location",
        ["transfers.moveFrom"] = "Only files and folders in a location can be moved",
        ["transfers.moveTo"] = "Choose a location to move the files to",
        ["transfers.copyIntoItself"] = "{path} can't be copied into itself",
        ["transfers.moveNowhere"] = "{path} is already in this folder",
        ["transfers.noDestinationFor"] = "Can't save to {destination}: {scheme} links aren't supported as a destination",
        ["locations.noKind"] = "{kind} storage isn't available. Install a plugin that provides it",
        ["locations.notAPath"] = "{path} isn't a valid path",
        ["locations.confirmSetting"] = "Confirm the {title} first. The server has {value}",
        ["locations.storageFailed"] = "Couldn't set up the storage: {reason}",
        ["resolvers.tooManyLinks"] = "Maximum of {most} links at once",
        ["locations.notFound"] = "Location {name} doesn't exist",
        ["locations.noTitle"] = "Enter a name for the location",
        ["locations.exists"] = "A location named {name} already exists",
        ["locations.unavailable"] = "Location {name} is unavailable: {problem}",
        ["locations.missing"] = "Location {name} is unavailable: {backend} isn't mounted",
        ["locations.silent"] = "Location {name} is unavailable: {backend} isn't responding",
        ["locations.readFailed"] = "Couldn't read the location: {reason}",
        ["locations.writeFailed"] = "Read access confirmed, but writing failed: {reason}",
        ["locations.testTimedOut"] = "The location didn't respond within {seconds} seconds",
        ["locations.detailsFailed"] = "Couldn't get the location's details: {reason}",
        ["locations.cantMove"] = "Location {name} doesn't support moving or renaming files",
        ["locations.cantDelete"] = "Location {name} doesn't support deleting files",
        ["locations.cantCreateFolders"] = "Location {name} doesn't support empty folders",
        ["locations.pathNotFound"] = "{path} not found in location {name}",
        ["locations.pathExists"] = "{path} already exists",
        ["locations.intoItself"] = "{path} can't be moved into itself",
        ["locations.notInTrash"] = "The item is no longer in the trash",
        ["locations.failed"] = "The operation failed: {reason}",
        ["locations.inUse"] = "{name} is used by {count, plural, one {a transfer} other {# transfers}} not yet completed ({transfers}). Wait until they finish, or remove them, then try again.",
        ["locations.shared"] = "{name} is still being seeded ({transfers}). Pause or remove the transfer first, then try again.",
        ["locations.beingWritten"] = "{path} is still being written. Try again once it's complete.",
        ["locations.contentChanged"] = "{path} was changed or deleted while it was read",
        ["locations.nothingSelected"] = "No files or folders selected",
        ["locations.archiveNotFound"] = "Archive {id} not found",
        ["locations.uploadNotFound"] = "Upload {id} not found",
        ["locations.uploadLength"] = "Invalid size of {path}",
        ["locations.uploadTooLong"] = "The content of {path} exceeds its size of {length} bytes",
        ["locations.uploadOffset"] = "The upload of {path} must continue at byte {offset}",
        ["locations.uploadIncomplete"] = "The upload of {path} is incomplete",
        ["locations.uploadInterrupted"] = "The upload was interrupted",
        ["plugins.notLoaded"] = "Plugin {id} isn't loaded",
        ["plugins.notInstalled"] = "Plugin {id} isn't installed",
        ["plugins.notTurnedOff"] = "Plugin {id} isn't disabled",
        ["plugins.builtIn"] = "{id} is built in",
        ["plugins.fileRefused"] = "Can't install this plugin: {reason}",
        ["plugins.noSetting"] = "Plugin {id} has no setting {key}",
        ["plugins.noEntryKind"] = "Plugin {id} has no entries of type {kind}",
        ["plugins.noEntry"] = "Entry {entry} not found in plugin {id}",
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
        ["settings.secretAgain"] = "Enter the {title} again, as the server's address changed",
        ["settings.unknown"] = "Unknown setting {key}",
        ["settings.number"] = "{title} must be a number",
        ["settings.boolean"] = "{title} must be on or off",
        ["settings.choice"] = "{title} must be one of {choices}",
        ["settings.maxActiveTransfers"] = "Simultaneous transfers must be at least 1",
        ["settings.connections"] = "Connections per transfer must be at least 1",
        ["settings.negativeLimit"] = "Limits can't be negative",
        ["settings.emptySource"] = "Enter an address for each plugin source",
        ["settings.unnamedSource"] = "Enter a name for each plugin source",
        ["settings.sameSource"] = "{address} is already a plugin source",
        ["settings.ruleFolder"] = "“{folder}” isn't a valid folder",
        ["settings.ruleName"] = "Unknown placeholder in folder: {name}",
        ["settings.ruleSite"] = "“{site}” isn't a valid site. Example: example.com",
        ["settings.ruleTransferType"] = "A rule can't be for this transfer type",
        ["settings.ruleType"] = "Unknown file type",
        ["settings.resolverOrder"] = "Each resolver can only appear once in the order",
        ["settings.scheme"] = "The color mode must be System, Light or Dark",
        ["settings.userAgent"] = "Invalid User-Agent. Use only Latin letters, digits and symbols.",
        ["settings.workFolderUse"] = "Invalid option for the work folder",
        ["settings.writeMode"] = "Invalid option for existing files",
        ["settings.language"] = "Unknown language",
        ["deviceFiles.none"] = "No files selected",
        ["deviceFiles.tooMany"] = "Maximum of {most} files at once",
        ["deviceFiles.path"] = "“{path}” isn't a valid file path",
        ["deviceFiles.samePath"] = "{path} is included more than once",
        ["deviceFiles.size"] = "Invalid size of {path}",
        ["deviceFiles.notFound"] = "Files {id} are no longer needed",
        ["deviceFiles.notWanted"] = "This part of the file isn't needed",
        ["deviceFiles.incomplete"] = "The upload was interrupted",
        ["workFolder.notAPath"] = "“{path}” isn't a full path to a folder",
        ["workFolder.notFound"] = "Work folder {path} doesn't exist",
        ["workFolder.missing"] = "Work folder {path} is unavailable: {backend} isn't mounted",
        ["workFolder.silent"] = "Work folder {path} is unavailable: {backend} isn't responding",
        ["workFolder.failed"] = "Work folder {path} can't be used: {reason}",
        ["workFolder.testTimedOut"] = "Work folder {path} didn't respond within {seconds} seconds",
    };

    /// <summary>Creates an error with its message key, its arguments and its English message.</summary>
    public static NaqelException Create(NaqelErrorCode code, string key, params (string Name, object? Value)[] arguments) =>
        Create(code, key, null, arguments);

    /// <summary>Creates an error with its message key, its arguments and its English message, caused by <paramref name="inner"/>.</summary>
    public static NaqelException Create(NaqelErrorCode code, string key, Exception? inner, params (string Name, object? Value)[] arguments)
    {
        var values = arguments.ToDictionary(
            argument => argument.Name,
            argument => Convert.ToString(argument.Value is Uri link ? LinkPasswords.Without(link) : argument.Value, CultureInfo.InvariantCulture) ?? "",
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
