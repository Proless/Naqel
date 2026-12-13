# 0028. Plugin translations are keyed by the ids plugins already have, and the desktop app formats its own with MessageFormat.NET

- **Status:** Accepted
- **Date:** 2026-12-12
- **Requirements:** NFR-USA-07

## Context

[ADR-0027](0027-localization-and-a-glossary.md) decided that plugins ship their translations as ICU catalogs in a `locales/` folder of their package, which the server serves for the UI, and that the desktop app's own text comes from catalogs in the same format, with a library chosen when it's built. It left open how text a plugin sends points to its message in those catalogs.

A plugin's text reaches the UI as data, in English: an engine's title, the facts it gives and a text fact's value ([ADR-0024](0024-a-page-per-engine-with-facts-as-data.md)), a setting's title and description, a kind of storage's and a service's title, its own name and description from its manifest, the questions it asks and the errors its transfers end with. Most of these already have an id that's stable and unique within the plugin: a setting's key, a fact's key, an engine's name, a kind of storage, a service. Questions and errors have none; their text depends on the case.

Naqel's own text of the same kinds, such as the *Direct* engine and the *Folder* kind of storage, comes through the same contracts.

## Decision

- **Message keys by convention, from the ids the contracts already carry,** in the plugin's catalog: `name` and `description` (from its manifest); `engines.<name>.title`; `facts.<key>.title`, and `facts.<key>.values.<text>` for a text fact's value; `settings.<key>.title` and `.description` for the plugin's settings; `storageKinds.<kind>.title`, and `storageKinds.<kind>.settings.<key>.title` and `.description`; `services.<service>.title`. A plugin adds no code for these.
- **Questions and job errors name their message** with optional `Key` and `Arguments` properties, as Naqel's own errors do (ADR-0027): a question's title is `<key>.title` and its message `<key>.message`; an error's message is `<key>`. The English the plugin gives stays, for API clients and as the fallback.
- **Catalogs are `locales/<language>.json`** beside the plugin's manifest, nested like the web UI's and in ICU MessageFormat. The English is in the plugin's code, so no English catalog is needed. A message missing from a language, or a plugin without catalogs, shows in English.
- **The server serves the translations** for a language with one operation, `IPluginOperations.GetTranslationsAsync(language)` (`GET /api/v1/plugins/translations/{language}`): each loaded plugin's catalog for that language, by plugin id, read by `PluginTranslations` when the plugin loads. A contract record that carries plugin text says which plugin it's from (`PluginId`), so the UI knows which catalog to use; `null` means Naqel's own, translated from the web UI's catalog under `builtIn.` with the same conventions.
- **Which plugin a question is from** is what Naqel knows of it: for a question about a job, the plugin of the job's engine; for one asked while signing in, the plugin of the service. A question asked by another plugin's resolver, during a job Naqel's own engine runs, has no `PluginId` and shows in English.
- **The desktop app formats its catalogs with MessageFormat.NET** (`Jeffijoe.MessageFormat`, MIT), which has CLDR's plural rules for every language.

## Consequences

- `StorageKindInfo`, `ServiceInfo` and `InteractionInfo` gain `PluginId`; `InteractionRequest` and `JobError` gain `Key` and `Arguments`. The plugin contract's version doesn't change, as all are optional.
- Renaming a setting's key, a fact's key or an engine's name loses its translations, as it would change what's stored anyway.
- A plugin's translations are checked by its own tests: the plugins that come with Naqel have a test that every catalog parses, uses only keys the plugin defines, and has every one of them (`PluginTranslationAssert`).
- Choices offered by a question, and a fact's numbers, aren't translated: they're values.

## Alternatives considered

- **An explicit key on every record with text:** uniform, but a bigger contract change, and every plugin author would write keys that its ids already give.
- **The English text as the key** (gettext's way): no contract change, but a reworded English sentence silently loses its translations, and it departs from ADR-0027's keys by name.
- **For the desktop app, Naqel's own formatter extended with Arabic's and German's plural rules:** no dependency, but plural rules written by hand, for those languages only.
