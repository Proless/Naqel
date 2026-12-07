# 0024. A page per engine, with the facts each engine gives as data

- **Status:** Accepted
- **Date:** 2026-12-07
- **Requirements:** FR-WEB-14

## Context

With BitTorrent, Naqel has a second engine, and the plan for phase 10 gives each engine a page of its own, under *Transfers*, which becomes the overview of them all. A torrent has much to say that a download over HTTP doesn't, such as its peers, seeds and ratio, and the engine as a whole has its own, such as its port and the DHT. Engines come from plugins, and the web UI can't run a plugin's code: it's built ahead of time, and its icons are bundled. A page per engine has to work for engines from the catalog that Naqel doesn't know.

## Decision

- **Facts as data:** an engine describes what it has to say as facts, the way plugins describe their settings: each with a key, a title, and a kind (text, a count, bytes, a rate or a ratio) with its value, so the UI writes every number the same way, in decimal units. An engine gives facts about itself (`ITransferEngine.Facts`), and about each job, with its progress (`JobSnapshot.Facts`); both are empty unless it gives some.
- **Live:** engines are listed with their facts, and those that change are published a few times a second (`EnginesProgressed`), next to the jobs' progress.
- **A page per engine:** the side bar's *Main* group has *Transfers*, the overview of every job, and below it a page for each engine, at `/transfers/<engine>`: its transfers, filtered on the page as the overview is, with its facts above them, and each job's facts in its row and its details. Naqel's own engine is called *Direct*: links, files and copies it does itself.
- **No engine code in the UI:** an engine Naqel doesn't know gets the same page; only icons are chosen by the UI, for the engines it knows, with one for the others.

## Consequences

- An engine from the catalog gets a page and shows what matters to it without a change to the UI.
- A fact can only be shown, not acted on: a table of peers or trackers to change, or a button of the engine's own, would need more than facts, which waits until an engine needs it.
- Facts add to every progress report; engines keep them short.

## Alternatives considered

- **A page built into the UI for BitTorrent:** richer, such as a table of peers, but every engine would need UI code, and engines from the catalog would get only the list.
- **Only the engine's transfers:** simplest, but a torrent's peers and ratio, and the engine's port and DHT, wouldn't show anywhere.
- **Facts as text the engine writes:** simpler for an engine, but sizes, rates and ratios would read differently from engine to engine and from the rest of the UI.
