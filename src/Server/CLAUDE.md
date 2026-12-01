# src/Server

## Naqel.Server

- **Endpoints** are minimal APIs in `Api/`, one per contract operation, with a `WithName` operation id named after it and a `WithSummary`. They only translate HTTP to `INaqel`; behaviour belongs in `src/App`. Access is in `Access/`.
- **Errors:** `ErrorHandler` turns `NaqelException` into problem details with `code`; unreadable requests are `InvalidArgument` (`ThrowOnBadRequest` is on, in production too). The hub passes errors as `HubException` messages starting with the code.
- **Events:** `EventsHub.Subscribe` starts its stream with `null` once subscribed (ADR-0010); `Naqel.Client` relies on it.
- **Access:** the fallback authorization policy requires a sign-in or an API key while there's a password; an endpoint open to anyone says `AllowAnonymous()` explicitly. Password and keys are hashes in `server-access.json` (ADR-0011).
- **OpenAPI:** the build writes it to `../Naqel.Web/openapi/naqel.json` without starting Naqel (`IsWritingOpenApiDescription`). After any API change, build, run `npm run generate` in `Naqel.Web`, and commit both; CI fails otherwise. Schema transformers in `NaqelServer.cs` make it say what the server writes.
- **JSON** is `NaqelJson`'s, with numbers strict (`ServerJson`).
- **Tests:** `tests/Server/Naqel.Server.Tests` runs the server through `WebApplicationFactory` as in production, with a web root of its own (`ServerFactory`): the API, errors, access (`AccessTests`), and `Naqel.Client` through the app's contract tests, open and with a password.

## Naqel.Web

- **Commands** (in `src/Server/Naqel.Web`): `npm ci`, `npm run generate` (types from `openapi/naqel.json` into `src/api/schema.d.ts`), `npm run check` (vue-tsc), `npm test` (Vitest), `npm run build` (into `../Naqel.Server/wwwroot`), `npm run dev` (Vite, `/api` sent to a server on 5080 or `NAQEL_SERVER`).
- **The API client** is `api` in `src/api/client.ts` (openapi-fetch): never hand-write request or response types; read answers through `dataOf` and the `Complete<T>` types, as properties with defaults are optional in the description. Failures throw `NaqelError` with the contract's code; a 401 signs the UI out.
- **State:** `state/naqel.ts` holds access, info, the events' status and the jobs; views use `useNaqel()`. Logic that can be tested without a browser goes in plain TypeScript modules (`format.ts`, `state/jobs.ts`) with Vitest tests next to them.
- **Events:** `api/events.ts` follows the hub: subscribe, list everything once subscribed, hold back events meanwhile, reconnect with backoff.
- **UI:** Naive UI components imported per file; light and dark follow the system. Match the desktop app's sections, names and formats (`format.ts` mirrors `Naqel.Presentation/Format.cs`).
- **Browser tests** (`e2e/`, Playwright) run against the Docker image through `deploy/docker/e2e-web.sh`, which starts one open server with folders to copy between and one with a password. Use `data-testid` or roles to find elements. They save screenshots; look at them after a UI change.
- TypeScript stays on 5.x until `vue-tsc` and `openapi-typescript` support 7.
