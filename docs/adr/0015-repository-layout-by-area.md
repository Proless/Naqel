# 0015. The repository laid out by area

- **Status:** Accepted
- **Date:** 2026-12-01

## Context

The repository grew from two libraries into libraries, an app core, a desktop app, a server, a web UI and plugins. Plugins sat beside `src`, tooling was mixed in `tools`, the Dockerfile sat at the root among build settings, and one `src/Directory.Build.props` held the libraries' settings for everything.

## Decision

Projects are grouped by area, the same under `src` and `tests`: `Libraries`, `App`, `Desktop`, `Server` and, in `src` only, `Plugins`. `tests` stays beside `src`, as in most .NET repositories, so test-only packages and settings stay out of what ships. Build tooling is in `build`, deployment in `deploy` (the Docker image in `deploy/docker`), docs in `docs` (`architecture`, `adr`, `requirements`, `guides`). Only what tools look for at the root stays there. Build settings follow the groups: `src/Directory.Build.props` for every shipped project, and a group's own for what only it needs. Each area has a `README.md` for people and a `CLAUDE.md` for Claude.

## Consequences

- Where a project belongs, and where its tests are, follows from its area.
- Paths are a level deeper; the Docker image is built with `-f deploy/docker/Dockerfile`.

## Alternatives considered

- **Tests inside `src`:** fewer folders at the root, but what ships and what doesn't mixed together.
- **A flat `src`:** what it was; the areas weren't visible.
