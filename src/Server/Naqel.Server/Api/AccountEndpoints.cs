using Naqel.Contracts;

namespace Naqel.Server.Api;

/// <summary>
/// <see cref="IAccountOperations"/> under <c>/accounts</c>.
/// </summary>
internal static class AccountEndpoints
{
    public static void MapAccounts(this IEndpointRouteBuilder api)
    {
        var accounts = api.MapGroup("/accounts").WithTags("Accounts");

        accounts.MapGet("/", (INaqel naqel, CancellationToken cancellationToken) => naqel.Accounts.ListAsync(cancellationToken))
            .WithName("ListAccounts").WithSummary("The accounts signed in to.");

        accounts.MapGet("/services", (INaqel naqel, CancellationToken cancellationToken) => naqel.Accounts.ListServicesAsync(cancellationToken))
            .WithName("ListServices").WithSummary("The services an account can sign in to.");

        // Signing in may prompt the user, so the request lasts until the response comes through the API. That can take
        // minutes, on the service's own page, and a proxy in front ends a request that's quiet for long: the sign-in goes on
        // without it, until the user responds to its prompt or declines
        accounts.MapPost("/{service}", (string service, SignInFor request, INaqel naqel, IHostApplicationLifetime lifetime, CancellationToken cancellationToken) =>
                naqel.Accounts.SignInAsync(service, request.Reference, lifetime.ApplicationStopping).WaitAsync(cancellationToken))
            .WithName("SignIn").WithSummary("Signs in to a service; the user's responses come in while it waits, through the prompts. It goes on when the request ends, and an event tells once the account is there.");

        accounts.MapDelete("/{service}/{accountId}", (string service, string accountId, INaqel naqel, CancellationToken cancellationToken) =>
            Endpoints.Done(naqel.Accounts.SignOutAsync(service, accountId, cancellationToken)))
            .WithName("SignOut").WithSummary("Signs out of an account and forgets its credentials.");
    }
}

/// <summary>What an account is signed in to for.</summary>
/// <param name="Reference">The link it's for, such as a transfer's that failed for want of an account, or <c>null</c></param>
internal sealed record SignInFor(Uri? Reference);
