# src/Server

## Naqel.Server

- **Endpoints** are minimal APIs in `Api/`, one per contract operation, with a `WithName` operation id named after it and a `WithSummary`. They only translate HTTP to `INaqel`; behaviour belongs in `src/App`. Access is in `Access/`.
- **Errors:** `ErrorHandler` turns `NaqelException` into problem details with `code`, and `key` and `arguments` where it names its message (the server's own in `Access/AccessErrors.cs`, kept with the web catalog by `ErrorMessagesTests`; the web UI's `errorOf` words them from `server.<key>`); unreadable requests are `InvalidArgument` (`ThrowOnBadRequest` is on, in production too). The hub passes errors as `HubException` messages starting with the code.
- **Contents** (`GET locations/{name}/content`, `GET …/archives/{id}/content`, `PUT …/uploads/{id}`) are streams, never held in memory: a file is anyone's, so it's sent as an attachment with `nosniff` and never with a type a browser would show; the framework answers ranges and `If-Range` from the stream's length and the `ETag`. A test can't have a request's content fail in the test server, which waits for it for good: break it off by canceling.
- **Events:** `EventsHub.Subscribe` starts its stream with `null` once subscribed; `Naqel.Client` relies on it.
- **Access:** the fallback authorization policy requires a sign-in or an API key while there's a password; an endpoint open to anyone says `AllowAnonymous()` explicitly. Password and keys are hashes in `server-access.json`.
- **Signing in to a service** lasts as long as the user takes on its page, so it isn't tied to its request, which a proxy in front may end (`AccountEndpoints`); the web UI takes one cut off (`wasCutOff`) as going on while its prompt is open.
- **OpenAPI:** the build writes it to `../Naqel.Web/openapi/naqel.json` without starting Naqel (`IsWritingOpenApiDescription`). After any API change, build, run `npm run generate` in `Naqel.Web`, and commit both; CI fails otherwise. Schema transformers in `NaqelServer.cs` make it say what the server writes, and `DescriptionLines` gives it the same line endings wherever it's built.
- **Logging:** the app traces its warnings (`Trace.TraceWarning`), such as a plugin's observer that failed; while Naqel runs, `TraceToLog` makes its warnings and errors the server's log, under the category `Naqel`.
- **The web UI's pages:** any address that isn't a file or the API serves `index.html` (`MapFallbackToFile`), not cached; that fallback takes no last segment with a dot, as a file's, so no address of the web UI has one (`lib/addresses.ts`). The files themselves are `WebFiles`': a file with a `.br` or `.gz` copy next to it, which publishing makes, is sent as the one the browser takes.
- **JSON** is `NaqelJson`'s, with numbers strict (`ServerJson`).
- **The desktop's API:** `DesktopServer` serves the same app for the desktop app's window, built by `NaqelServer.CreateForDesktop`: on `127.0.0.1` at a port the system picks, `AllowedHosts` 127.0.0.1, none of the server's configuration, and `DesktopAccess` instead of a password and keys, for a cookie of the app's run. Both sign windows in with one-time links (`SignInLinks`, redeemed at `/api/v1/auth/link?token=`): the desktop's own, and an app's with an API key on a server (`POST /api/v1/auth/sign-in-links`). Access code checks for `DesktopAccess` where the two differ; `AccessInfo.Desktop` tells the web UI.
- **Tests:** `tests/Server/Naqel.Server.Tests` runs the server through `WebApplicationFactory` as in production, with a web root of its own (`ServerFactory`): the API, errors, access (`AccessTests`), the desktop's API on a real loopback port (`DesktopServerTests`), and `Naqel.Client` through the app's contract tests, open and with a password.

## Naqel.Web

Its rules are in [Naqel.Web/CLAUDE.md](Naqel.Web/CLAUDE.md): read them before changing the web UI.
