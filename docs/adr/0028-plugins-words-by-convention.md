# 0028. Plugins' words come from their catalogs by keys their ids already give, and the desktop app's from MessageFormat.NET

- **Status:** Accepted
- **Date:** 2026-12-12
- **Requirements:** NFR-USA-07

## Context

[ADR-0027](0027-localization-and-a-glossary.md) decided that plugins ship their words as ICU catalogs in a `locales/` folder of their package, which the server serves for the UI, and that the desktop app's own words come from catalogs in the same format, with a library chosen when it's built. It left open how a text a plugin sends points to its message in those catalogs.

A plugin's words reach the UI as data, in English: an engine's title, the facts it gives and a text fact's value ([ADR-0024](0024-a-page-per-engine-with-facts-as-data.md)), a setting's title and description, a kind of storage's and a service's title, its own name and description from its manifest, the questions it asks and the errors its transfers end with. Most of these already have an id of their own that's stable and unique within the plugin: a setting's key, a fact's key, an engine's name, a kind of storage, a service. Questions and errors have none; their text depends on the case.

Naqel's own words of the same kinds, such as the *Direct* engine and the *Folder* kind of storage, come through the same contracts.

## Decision

- **Keys by convention, from the ids the contracts already carry,** in the plugin's catalog: `name` and `description` (its manifest's); `engines.<name>.title`; `facts.<key>.title`, and `facts.<key>.values.<text>` for a text fact's value; `settings.<key>.title` and `.description`, for the plugin's settings; `storageKinds.<kind>.title`, and `storageKinds.<kind>.settings.<key>.title` and `.description`; `services.<service>.title`. A plugin writes nothing new in its code for these.
- **A question and a job's error name their message** with an optional `Key` and `Arguments`, as Naqel's own errors do (ADR-0027): a question's title is `<key>.title` and its message `<key>.message`; an error's message is `<key>`. The English the plugin gives stays, for API clients and as the fallback.
- **Catalogs are `locales/<language>.json`** beside the plugin's manifest, nested like the web UI's and in ICU MessageFormat. English is the plugin's code; a catalog for English isn't needed. A message missing from a language, or a plugin without catalogs, shows in its English.
- **The server serves the plugins' words** for a language as one operation, `GetPluginWordsAsync(language)`: each loaded plugin's catalog for it, by plugin id. A contract that carries a plugin's words says which plugin they're from (`PluginId`), so the UI knows whose catalog to read; one without (`null`) is Naqel's own, worded from the web UI's catalog under `builtIn.` with the same conventions.
- **The desktop app formats its catalogs with MessageFormat.NET** (`Jeffijoe.MessageFormat`, MIT), which has CLDR's plural rules for every language.

## Consequences

- `StorageKindInfo`, `ServiceInfo` and `InteractionInfo` gain `PluginId`; `InteractionRequest` and `JobError` gain `Key` and `Arguments`. The contract's version doesn't change, as all are optional.
- Renaming a setting's key, a fact's key or an engine's name loses its translations, as it would change what's stored anyway.
- A plugin's words are checked by the plugin's own tests: the plugins that come with Naqel have a test that every catalog parses, uses only keys the plugin defines, and has every one of them.
- Choices offered by a question, and a fact's numbers, aren't translated: they're values.

## Alternatives considered

- **An explicit key on every record with text:** uniform, but a bigger contract change, and every plugin author would write keys that its ids already give.
- **The English text as the key** (gettext's way): no contract change, but a reworded English sentence silently loses its translations, and it departs from ADR-0027's keys by name.
- **For the desktop app, Naqel's own formatter grown to Arabic's and German's plurals:** no dependency, but plural rules written by hand, for those languages only.
