using System.Globalization;
using Naqel.Contracts;

namespace Naqel.Server.Access;

/// <summary>
/// The English message templates of the server's own errors, about its password, keys and sign-in links, by key
/// (ADR-0027), like the app's: the web UI translates each from its catalogs' <c>server.&lt;key&gt;</c>, which
/// <c>ErrorMessagesTests</c> keeps identical to these in English. Plain arguments only.
/// </summary>
internal static class AccessErrors
{
    public static readonly IReadOnlyDictionary<string, string> Templates = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["access.noPassword"] = "This Naqel Server has no password, so there's nothing to sign in with",
        ["access.wrongPassword"] = "That isn't the server's password",
        ["access.keysOnly"] = "Only an app with one of the server's API keys gets sign-in links",
        ["access.linkUsedDesktop"] = "This sign-in link was used already, or is too old: open Naqel from its window",
        ["access.linkUsed"] = "This sign-in link was used already, or is too old: open the server again from the app",
        ["access.desktopHasNone"] = "The desktop app's API is for its window only, so it has no password or API keys",
        ["access.passwordFromConfiguration"] = "The password is set in the server's configuration, so it's changed there",
        ["access.currentWrong"] = "The current password isn't right",
        ["access.passwordTooShort"] = "A password needs at least {count} characters",
        ["access.keyName"] = "An API key needs a name of up to 100 characters, such as the app that uses it",
        ["access.keyNotFound"] = "There's no API key {id}",
    };

    /// <summary>Creates an error with its message key, its arguments and its English message.</summary>
    public static NaqelException Create(NaqelErrorCode code, string key, params (string Name, object? Value)[] arguments)
    {
        var values = arguments.ToDictionary(
            argument => argument.Name,
            argument => Convert.ToString(argument.Value, CultureInfo.InvariantCulture) ?? "",
            StringComparer.Ordinal);
        var message = values.Aggregate(Templates[key], (text, value) => text.Replace($"{{{value.Key}}}", value.Value, StringComparison.Ordinal));
        return new NaqelException(code, message) { Key = key, Arguments = values };
    }
}
