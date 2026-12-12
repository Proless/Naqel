# 0027. Naqel speaks English, Arabic and German, from ICU messages and one glossary

- **Status:** Accepted
- **Date:** 2026-12-12
- **Requirements:** NFR-USA-07, NFR-USA-08, NFR-USA-09

## Context

Every word Naqel shows is English, written where it's used: in the web UI's 49 components and `src/lib`; in the server's errors, whose messages the UI shows as they come; in plugins, whose setting titles, questions and engine facts are English strings ([ADR-0024](0024-a-page-per-engine-with-facts-as-data.md)); and in the desktop app's tray, notifications and start-up errors. Numbers already go through `Intl`, but a relative time can come out in the browser's language beside English words. Twenty-one CSS properties assume left to right. And the words have drifted: *transfer* and *download* for one thing, *location*, *storage* and *destination*, *account* and *service*.

Naqel's name is Arabic, and its first design is drawn with Arabic in mind ([ADR-0025](0025-kufic-ledger-look-for-the-web-ui.md)), so Arabic, right to left and with six plural forms, is the language that proves the system; German, with its long words, proves the layout.

What's commonly done:

- **Message formats:** a library's own syntax (vue-i18n's), ICU MessageFormat (FormatJS, .NET libraries, every translation platform), or Fluent (Mozilla's, the best for grammar, the smallest ecosystem). A format needs CLDR's plural rules, which a library's own syntax often only approximates.
- **Keys:** the English text as its own key (gettext), or names (`transfers.empty.title`) with the English as their source.
- **Text from a server:** localized on the server by `Accept-Language`, or sent as a code with arguments for the client to word.
- **Text from extensions:** shipped with them as translation files.
- **Workflow:** files in the repository, with a platform such as Weblate or Crowdin on top once there are translators; pseudo-localization to find text that isn't in a catalog and layouts that are too tight; checks for missing keys and placeholders.
- **Terminology:** a glossary of terms, each with its definition, the word to use and the words to avoid, and its approved translations (TBX is the exchange format, which translation platforms import), checked against the text.

## Decision

- **A glossary first:** `docs/glossary.md` names every term the UI uses: its definition, the word to use, words to avoid, the name it has in the code and the API where that differs (the code's *job* is the UI's *transfer*), a note for translators, and its Arabic and German. The English UI follows it, and a unit test fails on a word to avoid in the English catalog. The docs follow it by convention.
- **ICU MessageFormat in JSON catalogs**, one per language, keyed by name (`transfers.empty.title`), with the English as the source and a note for translators where a message needs one. Plurals, numbers and dates go through CLDR and `Intl`, never assembled by hand.
- **The web UI uses vue-i18n with an ICU message compiler,** so Nuxt UI's own texts and its right to left follow the same language.
- **The server sends codes, not sentences:** an error gains a message key and its arguments beside its `code`, which the UI words; its English message stays, for API clients.
- **Plugins ship their words as data:** a `locales/` folder in their package, with catalogs in the same format, which the server serves for the UI to merge, as it can't run a plugin's code. A plugin without one is shown in its English.
- **The desktop app's own words** come from catalogs in the same format.
- **The language is one of Naqel's settings,** as the design is ([ADR-0026](0026-designs-for-the-web-ui.md)): the browser's, or one chosen, the same in every browser and the desktop app's window.
- **English, Arabic and German** from the start. Arabic is right to left: CSS uses logical properties only (`margin-inline-start`), which a Stylelint rule enforces as it does the tokens, and arrows that point the way of reading are mirrored.
- **Files in the repository only,** for now; a translation platform can be added later without changing the format. Tests fail on a key missing from a language, a placeholder a translation lacks or adds, and a key no one uses; pseudo-localization runs in the browser tests.

## Consequences

- Phase 12 in the architecture's plan: 12a the glossary, and the English UI made to follow it; 12b the catalogs, vue-i18n and every string of the web UI moved into them, the server's errors as codes, and the language as a setting; 12c right to left and Arabic; 12d German, and the plugins' and the desktop app's words. Content with choices, more protocols and Android move to 13, 14 and 15.
- Every new string is a key in the English catalog with its translations, and every new term goes into the glossary first.
- The Arabic and German texts are Claude's to begin with, from the glossary; a native speaker should review them before the first public release.
- The libraries' exceptions stay in English, as they're for developers.
- Adds vue-i18n and an ICU message format library to the web UI, and one to the desktop app, chosen when they're built.

## Alternatives considered

- **vue-i18n's own syntax:** the least to set up, but its plurals approximate CLDR's, which Arabic's six forms need, and .NET can't read it.
- **FormatJS alone, behind a composable of our own:** lighter, but without vue-i18n's tools, and Nuxt UI's texts would follow it separately.
- **Fluent:** the best for grammar, but fewer libraries and platforms read it, on .NET especially.
- **The English text as the key:** no names to invent, but changing a word in English changes the key in every language, which the glossary's changes would do often.
- **Localizing on the server:** one place for the words, but every server would have to know every language of every client, and the API's errors would change with the asker's language.
- **A translation platform from the start:** a place for translators, but for two languages and one maintainer, accounts, syncing and reviews cost more than they give.
- **Vale for the docs:** it would check them against the glossary too, but it's another tool; the UI's words matter most and a test covers them.
