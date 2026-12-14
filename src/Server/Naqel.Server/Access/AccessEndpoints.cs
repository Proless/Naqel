using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.RateLimiting;
using Naqel.Contracts;
using Naqel.Server.Api;

namespace Naqel.Server.Access;

/// <summary>
/// The server's own access under <c>/auth</c>: whether it has a password and the caller may use it, signing in and
/// out, the password, and the API keys. These are the server's, not the contracts', as Naqel in-process has no sign-in.
/// </summary>
internal static class AccessEndpoints
{
    private const string SignInLimit = "sign-in";

    /// <summary>Tries at signing in from one address, per minute, so a password can't be guessed quickly.</summary>
    public const int SignInsPerMinute = 10;

    public static void AddSignInLimit(this IServiceCollection services) => services.AddRateLimiter(limiter =>
    {
        limiter.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
        limiter.AddPolicy(SignInLimit, context => RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "",
            _ => new FixedWindowRateLimiterOptions { PermitLimit = SignInsPerMinute, Window = TimeSpan.FromMinutes(1) }));
    });

    public static void MapAccess(this IEndpointRouteBuilder api)
    {
        var auth = api.MapGroup("/auth").WithTags("Access");

        auth.MapGet("/", async (ServerAccess access, INaqel naqel, HttpContext context) =>
            {
                var ui = UiSettings.Of(await naqel.Settings.GetAsync(context.RequestAborted).ConfigureAwait(false));
                return context.RequestServices.GetService<DesktopAccess>() != null
                    ? new AccessInfo(false, false, context.User.Identity?.IsAuthenticated == true, ui) { Desktop = true }
                    : new AccessInfo(access.PasswordSet, access.PasswordFromConfiguration, !access.PasswordSet || context.User.Identity?.IsAuthenticated == true, ui);
            })
            .AllowAnonymous().WithName("GetAccess")
            .WithSummary("Whether the server has a password, whether this caller may use it, and how the UI shows itself before signing in.");

        auth.MapPost("/sign-in", async Task<NoContent> (SignInRequest request, ServerAccess access, HttpContext context) =>
        {
            NotOnTheDesktop(context);
            if (!access.PasswordSet)
            {
                throw AccessErrors.Create(NaqelErrorCode.InvalidState, "access.noPassword");
            }
            if (!access.CheckPassword(request.Password))
            {
                throw AccessErrors.Create(NaqelErrorCode.Unauthorized, "access.wrongPassword");
            }
            await context.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, Authentication.SignedIn(access)).ConfigureAwait(false);
            return TypedResults.NoContent();
        }).AllowAnonymous().RequireRateLimiting(SignInLimit).WithName("SignInToServer")
            .WithSummary("Signs in with the server's password, for a cookie that the web UI's requests carry.");

        auth.MapPost("/sign-out", async Task<NoContent> (HttpContext context) =>
        {
            await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme).ConfigureAwait(false);
            return TypedResults.NoContent();
        }).AllowAnonymous().WithName("SignOutOfServer").WithSummary("Ends the sign-in of this browser.");

        auth.MapPut("/password", async Task<NoContent> (PasswordRequest request, ServerAccess access, HttpContext context) =>
        {
            NotOnTheDesktop(context);
            access.SetPassword(request.CurrentPassword, request.Password);
            // Sign-ins with the old password end; the caller's goes on with the new one
            if (access.PasswordSet)
            {
                await context.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, Authentication.SignedIn(access)).ConfigureAwait(false);
            }
            else
            {
                await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme).ConfigureAwait(false);
            }
            return TypedResults.NoContent();
        }).WithName("SetServerPassword")
            .WithSummary("Sets, changes or, with a null password, removes the server's password; once it has one, this needs it.");

        auth.MapGet("/keys", (ServerAccess access, HttpContext context) =>
            {
                NotOnTheDesktop(context);
                return access.ListKeys();
            })
            .WithName("ListApiKeys").WithSummary("The server's API keys, without the keys themselves.");

        auth.MapPost("/keys", (CreateKeyRequest request, ServerAccess access, HttpContext context) =>
        {
            NotOnTheDesktop(context);
            var key = access.CreateKey(request.Name);
            return TypedResults.Created($"{context.Request.PathBase}/api/{NaqelServer.ApiVersion}/auth/keys/{Uri.EscapeDataString(key.Id)}", key);
        }).WithName("CreateApiKey").WithSummary("Makes an API key for an app; the key is in this answer only.");

        auth.MapDelete("/keys/{id}", (string id, ServerAccess access, HttpContext context) =>
        {
            NotOnTheDesktop(context);
            access.RemoveKey(id);
            return TypedResults.NoContent();
        }).WithName("RemoveApiKey").WithSummary("Removes an API key, so the app that used it can't any more.");

        // An app with an API key, such as the desktop app, asks for a link that signs its window in, so the key never
        // reaches a page
        auth.MapPost("/sign-in-links", (ServerAccess access, SignInLinks links, HttpContext context) =>
        {
            NotOnTheDesktop(context);
            if (access.PasswordSet && context.User.Identity?.AuthenticationType != Authentication.ApiKeyScheme)
            {
                throw AccessErrors.Create(NaqelErrorCode.Unauthorized, "access.keysOnly");
            }
            return TypedResults.Created((string?)null, new SignInLink(links.NewLink(context.Request.PathBase)));
        }).WithName("CreateSignInLink")
            .WithSummary("Makes a link that signs a browser in once, within a minute, for an app with an API key to open its window with.");

        // A link signs in once and goes on to the web UI: the desktop app's own window, or a window an app opens on the
        // server. Opened by a browser, not the web UI, so it's not in the API's description
        auth.MapGet("/link", async Task<IResult> (string? token, ServerAccess access, SignInLinks links, HttpContext context) =>
        {
            if (token == null || !links.Redeem(token))
            {
                throw AccessErrors.Create(NaqelErrorCode.Unauthorized, context.RequestServices.GetService<DesktopAccess>() != null ? "access.linkUsedDesktop" : "access.linkUsed");
            }
            if (context.RequestServices.GetService<DesktopAccess>() is { } desktop)
            {
                await context.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, Authentication.SignedIn(desktop)).ConfigureAwait(false);
            }
            else if (access.PasswordSet)
            {
                await context.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, Authentication.SignedIn(access)).ConfigureAwait(false);
            }
            return TypedResults.Redirect($"{context.Request.PathBase}/");
        }).AllowAnonymous().ExcludeFromDescription();
    }

    // The desktop app's API is its window's only: it has no password to sign in with or change, and no API keys
    private static void NotOnTheDesktop(HttpContext context)
    {
        if (context.RequestServices.GetService<DesktopAccess>() != null)
        {
            throw AccessErrors.Create(NaqelErrorCode.NotSupported, "access.desktopHasNone");
        }
    }
}

/// <summary>
/// The server's access, as the caller sees it.
/// </summary>
/// <param name="PasswordSet">Whether the server has a password; without one, anyone who reaches it can use it</param>
/// <param name="PasswordFromConfiguration">Whether the password is set in the server's configuration, not through the API</param>
/// <param name="Allowed">Whether this caller may use the server: it has no password, or the caller signed in or sent an API key</param>
/// <param name="Ui">The settings the UI shows itself in, which it needs before signing in</param>
internal sealed record AccessInfo(bool PasswordSet, bool PasswordFromConfiguration, bool Allowed, UiSettings Ui)
{
    /// <summary>Whether this is the desktop app's own API, for its window only: it has no password or API keys.</summary>
    public bool Desktop { get; init; }
}

/// <summary>
/// The settings the UI shows itself in, from Naqel's settings: anyone who reaches the server sees them, so its sign-in
/// page looks and speaks as the UI does.
/// </summary>
/// <param name="Design">The design the UI is drawn in, by its id</param>
/// <param name="Scheme">Whether the UI is light, dark, or as the system it's shown on is</param>
/// <param name="Language">The language the UI speaks, or <c>null</c> for the browser's</param>
internal sealed record UiSettings(string Design, ColorScheme Scheme, string? Language)
{
    public static UiSettings Of(NaqelSettings settings) => new(settings.Design, settings.Scheme, settings.Language);
}

/// <summary>Signing in with the server's password.</summary>
/// <param name="Password">The password</param>
internal sealed record SignInRequest(string Password);

/// <summary>A new password, or <c>null</c> for none; changing one needs the current one.</summary>
/// <param name="CurrentPassword">The current password, while there's one</param>
/// <param name="Password">The new password, at least eight characters, or <c>null</c> to remove it</param>
internal sealed record PasswordRequest(string? CurrentPassword, string? Password);

/// <summary>A link that signs a browser in once.</summary>
/// <param name="Url">The link's path on the server, to open within a minute</param>
internal sealed record SignInLink(string Url);

/// <summary>A new API key.</summary>
/// <param name="Name">What it's for, such as the app that uses it</param>
internal sealed record CreateKeyRequest(string Name);
