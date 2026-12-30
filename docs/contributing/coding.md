# Coding guide

How Naqel's code is written. Tools check what they can: the compiler, the analyzers and `.editorconfig` for C#, the type check and Stylelint for the web UI. This guide is about the rest. What a page looks like is in the [UI design guide](ui-design.md), and tests are in the [testing guide](testing.md).

## Where code goes

```
 Naqel.Web ─────────── the web UI, in a browser or in the desktop app's window
     │  REST API and live events
 Naqel.Server ──────── the API            Naqel.Desktop ── the window, the tray, the system
     │                                         │
 Naqel.Contracts ───── every operation and event the UIs use
     │
 Naqel.Application ─── the app: its settings, locations and plugins, in one data folder
     │
 Naqel.Manager ─────── transfers, the queue, engines and the plugin host        Plugins
     │                                                                             │
 Naqel.Core, Naqel.Http, … ── the libraries, usable without the app ◄──────────────┘
```

Each layer uses only those below it.

- **Behaviour goes below the UIs,** so the desktop app, the server and the API all have it. The web UI only shows it, and an endpoint only translates HTTP.
- **A site or a service is a plugin.** Nothing outside a plugin knows about one, and a plugin uses only what the contracts, `Naqel.Plugins`, offer, never the app's own parts, which the build checks. If that's too little, the contract grows for every plugin, not for one.
- **A protocol is a library** of its own, with a plugin that brings it into the app.
- **`Naqel.Core` depends only on `Naqel.Abstractions`** and does only local work. So does each protocol's library, never on `Naqel.Core`, as a plugin carries it; what several of them need is in `src/Libraries/Shared`, compiled into each.
- **What differs between Windows and Linux stays in one place,** a method or a small interface that reads the same for both, so the code around it needn't ask which system it runs on. There's no code for Apple's systems.

## Simple first

- **Solve the problem at hand.** No options, layers or interfaces for what might come later. An interface needs two implementations, or a test that can't do without it.
- **One way to do each thing.** Look for what's there before writing it again, and when something is replaced, the old one goes in the same change.
- **Fix the cause, not the symptom.** A delay, a retry or a caught exception that hides a fault isn't a fix. If a workaround for someone else's fault can't be avoided, say in a comment what it's for, with a link, and when it can go.
- **Split what does too much.** A class has one job that fits in a sentence without "and".
- **No dead code:** nothing commented out, no unused members, no `TODO` without an issue.

## C#

- **Names** say what something is for: `LongestWait`, not `Timeout2`. Private fields are `_camelCase`, constants and `static readonly` fields `PascalCase`, and asynchronous methods end in `Async`.
- **Immutable by default:** records for data, `readonly` fields, and `IReadOnlyList<T>` and the like in what others see.
- **Null** means something is missing, and the type says so. `!` is only for what the compiler can't know, never to silence it.
- **Asynchronous code** is asynchronous all the way: no `.Result` or `.Wait()`, but where .NET itself asks for a synchronous method, such as `Stream.Read`, and no `async void`. Methods take a `CancellationToken` and pass it on. Library and app code uses `ConfigureAwait(false)`; code of the desktop app's window doesn't need it.
- **Time** comes from a `TimeProvider`, so a test can set it.
- **Locks** are held briefly, and never while waiting for a disk, a network or a plugin.
- **Errors** the user can meet are a `NaqelException` with a code, worded by the web UI in the user's language. Catch only what you can handle, by its type. What fails halfway leaves things as they were.
- **Logging** below the server is .NET's `Trace`, which the server writes to its log.
- **Comments** say why, not what. Every public member has an XML comment that says what it's for.
- **Switching off a warning** needs a reason beside it, for the fewest lines possible.

## TypeScript and Vue

- **Components** use `<script setup lang="ts">` and stay small. Logic that works without a browser is a plain function in `src/lib`, with its test beside it; what several components share is in `src/composables`, and what the server knows is in a store in `src/stores`.
- **Types** of the API are generated, never written by hand, and there's no `any`.
- **Words** the user sees are messages in `src/locales`, in English, Arabic and German, never text in a component.
- **Looks** come from the design tokens and the shared components. The [UI design guide](ui-design.md) has the rules.
- **Style:** two spaces, single quotes, no semicolons.

## Security

- **Secrets** are encrypted where they're kept, or hashed where that's enough. They're never in the code, a log, an error, a link or a test's output.
- **Whatever comes from outside is wrong until it's checked:** links, file names, a server's answers, a plugin's data. A name from outside never leaves its folder, and a size from outside never decides how much memory is taken.
- **What's sent as a file is never shown as a page,** as it's anyone's content.
- **Nothing is sent anywhere** the user didn't ask for: no telemetry, and no fonts or scripts from other hosts.
- **What's downloaded to run is checked** against its publisher's checksum first.

## Dependencies

Each one is code we answer for, so ask in an issue before adding one. It should:

- do what would take us real effort to do well, not save a few lines;
- be maintained, and work on Windows and Linux;
- have a licence that fits MIT, and be listed with it on the *About* page, which a test checks;
- not do what another one here already does.

Dependabot proposes updates every week. A security update goes first.

## Line endings

Every text file has LF line endings, on Windows too, which `.gitattributes` and `.editorconfig` see to.
