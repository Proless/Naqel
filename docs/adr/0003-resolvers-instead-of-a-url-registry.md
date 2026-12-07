# 0003. Resolvers instead of a URL registry

- **Status:** Accepted
- **Date:** 2026-12-01 (recorded; decided with the resolver contracts)
- **Requirements:** FR-LIB-05, FR-PLG-04

## Context

The libraries' roadmap planned a URL registry, where each protocol package registers its schemes and a URL becomes a source or target. Sites need more: a link to a page resolves to files, references to resolve further, or content with choices, and the app has to order site, format and protocol handlers.

## Decision

Turning references into sources and targets is done by resolvers (`ISourceResolver`, `ITargetResolver`), core abstractions the caller passes to `Resolve`. There is no registry in the libraries; the app's plugin host is where resolvers are found and ordered: site first, then format, then protocol.

## Consequences

- A library user chooses exactly which resolvers apply, with no global state.
- Site plugins compose with protocol ones by returning references that resolve further.
- The libraries' roadmap still lists the registry; it's to be dropped (a TODO in `CLAUDE.md`).

## Alternatives considered

- **A registry of URL schemes:** simple for protocols, but it can't express a site resolving a page into other links, nor ordering by role.
