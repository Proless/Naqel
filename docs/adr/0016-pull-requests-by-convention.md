# 0016. Pull requests by convention, keeping topic commits

- **Status:** Accepted
- **Date:** 2026-12-01

## Context

Changes went to `main` directly, reviewed in conversation. With more areas, docs and contributors, each change needs a place to be described, checked by CI and reviewed before it lands.

## Decision

Every change reaches `main` through a pull request from a branch, described with the PR template, green in CI, and reviewed by the maintainer, who merges it. It's a convention, written in `CONTRIBUTING.md` and `CLAUDE.md`, not enforced by branch protection. Commits stay one per topic and are kept when merging (rebase or merge commit, not squash). A pull request that builds on another one that's still open is stacked on its branch.

## Consequences

- `main` stays green and each change has its description and checks.
- The maintainer can still push directly in an emergency.
- Stacked pull requests need their base updated once the one below merges.

## Alternatives considered

- **Branch protection requiring pull requests and CI:** stronger, and can be turned on later without changing the workflow.
- **Squash merges:** one commit per pull request, losing the topic commits.
