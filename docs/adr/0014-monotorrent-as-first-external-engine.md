# 0014. MonoTorrent as the first engine besides Naqel's own

- **Status:** Accepted
- **Date:** 2026-12-01 (recorded; decided with the architecture plan; to be built in phase 10)
- **Requirements:** FR-ENG-01, FR-ENG-02

## Context

Some protocols, BitTorrent above all, are too large to implement as a Naqel protocol. They need an engine of their own behind the manager's engine contract.

## Decision

BitTorrent comes through MonoTorrent, MIT-licensed and in-process on every platform, behind an `ITransferEngine` adapter. The contract is fully async and allows engines in other processes too, so programs such as qBittorrent could follow as separate programs.

## Consequences

- The engine contract is proven by a second, very different engine.
- GPL programs stay separate programs, never linked.

## Alternatives considered

- **libtorrent bindings:** native code per platform.
- **Driving qBittorrent or Transmission:** a separate program to install and run.
