using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Naqel.Contracts;

namespace Naqel.Server;

/// <summary>
/// Answers a <see cref="NaqelException"/> with problem details: the HTTP status that fits its code, and the code
/// itself as <c>code</c>, so a client throws the same exception again. A request the API can't read, such as
/// malformed JSON or a value the contracts' records refuse, is <see cref="NaqelErrorCode.InvalidArgument"/>.
/// </summary>
internal sealed class ErrorHandler(IProblemDetailsService problems) : IExceptionHandler
{
    /// <summary>The problem details' extension that holds the <see cref="NaqelErrorCode"/>.</summary>
    public const string CodeKey = "code";

    /// <summary>The message's key in the UI's catalogs, and its arguments, where it has them.</summary>
    public const string MessageKey = "key";

    /// <summary>The values the message names, by their names in it.</summary>
    public const string ArgumentsKey = "arguments";

    /// <summary>The service to sign in to, where that's what's needed.</summary>
    public const string ServiceKey = "service";

    public static int StatusOf(NaqelErrorCode code) => code switch
    {
        NaqelErrorCode.NotFound => StatusCodes.Status404NotFound,
        NaqelErrorCode.AlreadyExists or NaqelErrorCode.InvalidState => StatusCodes.Status409Conflict,
        NaqelErrorCode.InvalidArgument => StatusCodes.Status400BadRequest,
        NaqelErrorCode.NotSupported or NaqelErrorCode.UnsupportedLink or NaqelErrorCode.SignInNeeded => StatusCodes.Status422UnprocessableEntity,
        NaqelErrorCode.Unauthorized => StatusCodes.Status401Unauthorized,
        _ => StatusCodes.Status500InternalServerError
    };

    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        var naqel = exception switch
        {
            NaqelException known => known,
            BadHttpRequestException { InnerException: { } reason } => new NaqelException(NaqelErrorCode.InvalidArgument, reason.Message, exception),
            BadHttpRequestException bad => new NaqelException(NaqelErrorCode.InvalidArgument, bad.Message, exception),
            // NaqelApp throws only NaqelException, so this comes from reading the request, such as a negative limit
            ArgumentException argument => new NaqelException(NaqelErrorCode.InvalidArgument, argument.Message, exception),
            _ => null
        };
        if (naqel == null)
        {
            return false;
        }
        httpContext.Response.StatusCode = StatusOf(naqel.Code);
        var details = new ProblemDetails
        {
            Status = httpContext.Response.StatusCode,
            Title = naqel.Code.ToString(),
            Detail = naqel.Message,
            Extensions = { [CodeKey] = naqel.Code.ToString() }
        };
        if (naqel.Key is { } key)
        {
            details.Extensions[MessageKey] = key;
            details.Extensions[ArgumentsKey] = naqel.Arguments;
        }
        if (naqel.Service is { } service)
        {
            details.Extensions[ServiceKey] = service;
        }
        return await problems.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            Exception = exception,
            ProblemDetails = details
        }).ConfigureAwait(false);
    }
}

/// <summary>
/// Hands a <see cref="NaqelException"/> in a hub to the client as a <see cref="HubException"/> whose message starts
/// with its code, such as <c>FellBehind: ...</c>; SignalR hides other exceptions' messages.
/// </summary>
internal sealed class HubErrorFilter : IHubFilter
{
    public async ValueTask<object?> InvokeMethodAsync(HubInvocationContext invocationContext, Func<HubInvocationContext, ValueTask<object?>> next)
    {
        try
        {
            return await next(invocationContext).ConfigureAwait(false);
        }
        catch (NaqelException ex)
        {
            throw ToHubException(ex);
        }
    }

    public static HubException ToHubException(NaqelException exception) => new($"{exception.Code}: {exception.Message}", exception);
}
