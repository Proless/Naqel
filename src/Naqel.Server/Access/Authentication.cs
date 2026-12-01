using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Naqel.Application;
using Naqel.Contracts;

namespace Naqel.Server.Access;

/// <summary>
/// Signing in to the server: a cookie for the web UI, signed in with the password, and API keys as
/// <c>Authorization: Bearer</c> for apps. Every endpoint needs one of them while the server has a password, unless
/// it allows anyone, such as <c>/api/info</c>.
/// </summary>
internal static class Authentication
{
    public const string Scheme = "Naqel";
    public const string ApiKeyScheme = "ApiKey";
    public const string StampClaim = "naqel:stamp";

    /// <param name="services">The server's services</param>
    /// <param name="keepKeys">Whether to keep the cookie's keys in the data folder; not while the build only writes the
    /// OpenAPI description</param>
    public static void AddNaqelAccess(this IServiceCollection services, bool keepKeys)
    {
        services.AddSingleton<ServerAccess>();

        // The cookie's keys stay in the data folder, so sign-ins survive a restart. As with Naqel's own keys, Windows
        // encrypts them for the user; elsewhere the data folder's permissions keep them
        services.AddDataProtection().SetApplicationName("Naqel Server");
        services.AddOptions<KeyManagementOptions>().Configure<NaqelAppOptions, ILoggerFactory>((keys, app, logging) =>
        {
            if (!keepKeys)
            {
                keys.XmlRepository = new KeysInMemory();
                return;
            }
            keys.XmlRepository = new Microsoft.AspNetCore.DataProtection.Repositories.FileSystemXmlRepository(
                new DirectoryInfo(Path.Combine(app.DataDirectory, "server-keys")), logging);
            if (OperatingSystem.IsWindows())
            {
                keys.XmlEncryptor = new Microsoft.AspNetCore.DataProtection.XmlEncryption.DpapiXmlEncryptor(protectToLocalMachine: false, logging);
            }
        });

        services.AddAuthentication(Scheme)
            .AddPolicyScheme(Scheme, "A sign-in cookie or an API key", options => options.ForwardDefaultSelector = context =>
                context.Request.Headers.Authorization.ToString().StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) || IsEventsWithToken(context.Request)
                    ? ApiKeyScheme
                    : CookieAuthenticationDefaults.AuthenticationScheme)
            .AddCookie(options =>
            {
                options.Cookie.Name = "naqel";
                options.Cookie.HttpOnly = true;
                options.Cookie.SameSite = SameSiteMode.Strict;
                options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
                options.ExpireTimeSpan = TimeSpan.FromDays(30);
                options.SlidingExpiration = true;
                // A sign-in made with an earlier password ends with it
                options.Events.OnValidatePrincipal = context =>
                {
                    var access = context.HttpContext.RequestServices.GetRequiredService<ServerAccess>();
                    if (!access.PasswordSet || context.Principal?.FindFirstValue(StampClaim) != access.PasswordStamp)
                    {
                        context.RejectPrincipal();
                    }
                    return Task.CompletedTask;
                };
            })
            .AddScheme<AuthenticationSchemeOptions, ApiKeyHandler>(ApiKeyScheme, null);

        services.AddSingleton<IAuthorizationHandler, AccessHandler>();
        services.AddSingleton<IAuthorizationMiddlewareResultHandler, UnauthorizedAsProblem>();
        services.AddAuthorizationBuilder().SetFallbackPolicy(new AuthorizationPolicyBuilder().AddRequirements(new AccessRequirement()).Build());
    }

    /// <summary>The principal of a sign-in with the password, for the cookie.</summary>
    public static ClaimsPrincipal SignedIn(ServerAccess access) =>
        new(new ClaimsIdentity([new Claim(ClaimTypes.Name, "naqel"), new Claim(StampClaim, access.PasswordStamp)], CookieAuthenticationDefaults.AuthenticationScheme));

    // Browsers can't send headers with WebSockets or server-sent events, so the hub also takes the key as access_token
    private static bool IsEventsWithToken(HttpRequest request) =>
        request.Path.StartsWithSegments($"/api/{NaqelServer.ApiVersion}/events", StringComparison.Ordinal) && request.Query.ContainsKey("access_token");

    /// <summary>Keys that are forgotten when the process ends, so writing the OpenAPI description leaves no files.</summary>
    private sealed class KeysInMemory : Microsoft.AspNetCore.DataProtection.Repositories.IXmlRepository
    {
        private readonly List<System.Xml.Linq.XElement> _elements = [];

        public IReadOnlyCollection<System.Xml.Linq.XElement> GetAllElements() => [.. _elements];

        public void StoreElement(System.Xml.Linq.XElement element, string friendlyName) => _elements.Add(element);
    }

    /// <summary>An API key, from <c>Authorization: Bearer</c>, or <c>access_token</c> on the events hub.</summary>
    private sealed class ApiKeyHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder, ServerAccess access)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var header = Request.Headers.Authorization.ToString();
            var key = header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? header["Bearer ".Length..].Trim()
                : IsEventsWithToken(Request) ? Request.Query["access_token"].ToString()
                : null;
            if (string.IsNullOrEmpty(key))
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }
            if (access.FindKey(key) is not { } found)
            {
                return Task.FromResult(AuthenticateResult.Fail("Not one of the server's API keys"));
            }
            var identity = new ClaimsIdentity([new Claim(ClaimTypes.Name, found.Name), new Claim("naqel:key", found.Id)], ApiKeyScheme);
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), ApiKeyScheme)));
        }
    }

    /// <summary>Open while the server has no password; otherwise signed in or with an API key.</summary>
    private sealed class AccessRequirement : IAuthorizationRequirement;

    private sealed class AccessHandler(ServerAccess access) : AuthorizationHandler<AccessRequirement>
    {
        protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, AccessRequirement requirement)
        {
            if (!access.PasswordSet || context.User.Identity?.IsAuthenticated == true)
            {
                context.Succeed(requirement);
            }
            return Task.CompletedTask;
        }
    }

    /// <summary>Answers a request without access with problem details, coded as the contracts say, not a redirect.</summary>
    private sealed class UnauthorizedAsProblem(IProblemDetailsService problems) : IAuthorizationMiddlewareResultHandler
    {
        private readonly AuthorizationMiddlewareResultHandler _default = new();

        public async Task HandleAsync(RequestDelegate next, HttpContext context, AuthorizationPolicy policy, PolicyAuthorizationResult authorizeResult)
        {
            if (authorizeResult.Succeeded)
            {
                await _default.HandleAsync(next, context, policy, authorizeResult).ConfigureAwait(false);
                return;
            }
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            context.Response.Headers.WWWAuthenticate = "Bearer";
            await problems.WriteAsync(new ProblemDetailsContext
            {
                HttpContext = context,
                ProblemDetails = new ProblemDetails
                {
                    Status = StatusCodes.Status401Unauthorized,
                    Title = nameof(NaqelErrorCode.Unauthorized),
                    Detail = "This Naqel Server has a password: sign in with it, or send one of its API keys as Authorization: Bearer",
                    Extensions = { [ErrorHandler.CodeKey] = nameof(NaqelErrorCode.Unauthorized) }
                }
            }).ConfigureAwait(false);
        }
    }
}
