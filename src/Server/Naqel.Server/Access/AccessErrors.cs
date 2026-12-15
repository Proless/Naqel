using System.Globalization;
using Naqel.Contracts;

namespace Naqel.Server.Access;

/// <summary>
/// The English message templates of the server's own errors, about its password, keys and sign-in links, by key, like the app's: the web UI translates each from its catalogs' <c>server.&lt;key&gt;</c>, which
/// <c>ErrorMessagesTests</c> keeps identical to these in English. Plain arguments only.
/// </summary>
internal static class AccessErrors
{
    public static readonly IReadOnlyDictionary<string, string> Templates = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["access.noPassword"] = "This server has no password",
        ["access.wrongPassword"] = "Incorrect password",
        ["access.keysOnly"] = "Only apps with an API key can request sign-in links",
        ["access.linkUsedDesktop"] = "This sign-in link has expired. Open Naqel from the desktop app.",
        ["access.linkUsed"] = "This sign-in link has expired. Open the server again from the app.",
        ["access.desktopHasNone"] = "The desktop app has no password or API keys",
        ["access.passwordFromConfiguration"] = "The password is set in the server's configuration and can only be changed there",
        ["access.currentWrong"] = "Incorrect current password",
        ["access.passwordTooShort"] = "The password must have at least {count} characters",
        ["access.keyName"] = "Enter a name of up to 100 characters",
        ["access.keyNotFound"] = "API key {id} doesn't exist",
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
