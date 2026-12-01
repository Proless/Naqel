# 0010. Events over a SignalR stream

- **Status:** Accepted
- **Date:** 2026-12-01 (recorded; decided in phase 6)
- **Requirements:** FR-EVT-01 to FR-EVT-04

## Context

The contracts' events (jobs that changed, progress a few times a second, questions, changes to locations, plugins and settings) have to reach every UI live, in browsers too, with the in-process meaning kept: a subscription hears everything from the moment it's made, and one that falls behind is told so.

## Decision

The server's events are a SignalR hub at `/api/v1/events`, whose `Subscribe` method streams the contracts' events, each with its `type`. The stream starts with `null` once the subscription is in place; `Naqel.Client` holds its operations until its subscriptions are, so subscribing then acting hears the change. Falling behind ends the stream with an error starting `FellBehind:`; a lost connection ends it too, and the UI lists everything again when it reconnects.

## Consequences

- WebSockets, server-sent events and long polling all work, through proxies too.
- Clients exist for .NET, JavaScript and Java (Android).
- The `null` marker is part of the hub's protocol, which non-.NET clients follow too.

## Alternatives considered

- **Server-sent events alone:** simpler, but one-way, without SignalR's fallbacks and clients.
- **Polling the REST API:** progress a few times a second would be many requests, and changes would be missed between them.
