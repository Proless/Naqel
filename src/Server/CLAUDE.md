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
- **Design:** follow [docs/guides/ui-design.md](../../docs/guides/ui-design.md) and its review checklist (ADR-0017). Every colour, size, radius, shadow and duration is a token from `src/styles/tokens.css`, used as `var(--…)`; never a hard-coded value in a component. One accent; status colours only for status, always with a word or an icon. Check light and dark, and 375px.
- **Components:** Nuxt UI is replacing our own (ADR-0019), from 7b on, screen by screen, themed by the tokens; until a screen moves, feature components use only `src/components/ui` (`Base*`, `EmptyState`, `SkeletonRows`, `ToastRegion`); add a primitive there before using one elsewhere. Dialogs, drawers, tooltips and toasts are on Reka UI, for focus and announcements; icons are `lucide-vue-next`, `aria-hidden` when decorative, and an icon-only button is `BaseIconButton` with a label. A component whose root is a Reka part that renders no element (a tooltip) must pass `$attrs` on (`inheritAttrs: false`), or `@click` is lost.
- **Layout:** `components/layout` (`AppShell`, `AppHeader`, `AppSidebar`, `PageHeader`); breakpoints and the side bar's state in `composables/useLayout.ts`, the theme in `useTheme.ts` (kept as `naqel-theme`, which `index.html` reads too), toasts in `useToasts.ts`, the title in `usePageTitle.ts`.
- **The API client** is `api` in `src/api/client.ts` (openapi-fetch): never hand-write request or response types; read answers through `dataOf` and the `Complete<T>` types, as properties with defaults are optional in the description. Failures throw `NaqelError` with the contract's code; a 401 signs the UI out.
- **State** is in Pinia stores: `stores/server.ts` (access, info, the events' status, the default destination, following the events, signing in and out, the password) and `stores/downloads.ts` (the jobs by id). Logic that can be tested without a browser goes in `src/lib` (`format.ts`, `jobs.ts`) with Vitest tests next to it; `format.ts` mirrors `Naqel.Presentation/Format.cs` (decimal units).
- **Events:** `api/events.ts` follows the hub: subscribe, list everything once subscribed, hold back events meanwhile, reconnect with backoff.
- **Browser tests** (`e2e/`, Playwright) run against the Docker image through `deploy/docker/e2e-web.sh`: `servers.open` (with folders to copy between), `servers.protected` (a password), `servers.fresh` (for a test that gives it a password). Find elements by role, label or `data-testid`; call `settled(page)` before a screenshot. `gallery.spec.ts` shows a row in every state from `e2e/jobs.ts`; after a UI change, look at the screenshots in `test-results/screenshots`.
- TypeScript stays on 5.x until `vue-tsc` and `openapi-typescript` support 7.
