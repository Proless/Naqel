# 0013. A Docker image for Linux, published to GitHub

- **Status:** Accepted
- **Date:** 2026-12-01
- **Requirements:** FR-SRV-10, NFR-PLT-03, NFR-SEC-06

## Context

The server is meant for home servers and NASes, many of them ARM, mostly running containers.

## Decision

`deploy/docker/Dockerfile` builds an image for linux/amd64 and linux/arm64 on ASP.NET Core's runtime image, running as a user of its own on port 8080, with its data in the `/data` volume and the web UI built in. It brings the HTTP plugin in a feed of its own until plugins are on NuGet. Each version tag publishes it to GitHub's container registry as `ghcr.io/proless/naqel`, tagged with the version, and `latest` for releases that aren't prereleases.

## Consequences

- An arm64 image builds without emulation, as nothing runs in its final stage.
- A mounted downloads folder must be writable by the image's user (id 1654).
- No Windows container image; on Windows the server runs as a program.
- CI builds the image and runs it on every push: a smoke test and the web UI's browser tests.

## Alternatives considered

- **Docker Hub:** another account and secret; GitHub's registry comes with the repository.
- **A self-contained single binary:** possible later, for running without Docker.
