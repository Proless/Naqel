# 0001. Record architecture decisions

- **Status:** Accepted
- **Date:** 2026-12-01

## Context

The reasons behind Naqel's design were spread over the architecture plan's decision table, the libraries' design, commit messages and conversations. A contributor, human or AI, couldn't tell which choices were deliberate and what they were weighed against.

## Decision

Significant decisions are recorded as numbered ADRs in `docs/adr`, one per file, in the pull request that makes them, following [template.md](template.md). Decisions made before are recorded from the docs that describe them.

## Consequences

- A pull request that makes such a decision adds an ADR; review covers it with the code.
- The architecture docs describe the design as it is and link the ADRs for why.
- Accepted ADRs aren't rewritten; a changed decision supersedes them.

## Alternatives considered

- **Decisions in the architecture plan only:** what it did before; a table row holds the decision but not the reasons or the alternatives.
- **Decisions in pull request descriptions:** they're not versioned with the code and are hard to find later.
