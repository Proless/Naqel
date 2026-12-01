# 0002. One transfer model for downloads, uploads and copies

- **Status:** Accepted
- **Date:** 2026-12-01 (recorded; decided with the first libraries)
- **Requirements:** FR-LIB-01, FR-LIB-02

## Context

A download, an upload and a copy between two servers all need parts in parallel, retries that continue, timeouts, speed limits, progress, checkpoints and checksums. Writing these per protocol, or per direction, multiplies the code and the bugs.

## Decision

Every transfer moves bytes from an `ITransferSource` to an `ITransferTarget` through one engine (`Transfer.From(source).To(target)`). Protocols only read and write byte ranges; everything else is the engine's. Each remote protocol is a package of its own, built only on the public contracts.

## Consequences

- A new protocol gets every engine feature at once, and a copy between two protocols needs no new code.
- The engine's guarantees are pinned once by tests, including property-based ones, for every protocol.
- The contracts have to describe what each side can do (capabilities such as repeatable writes, splittable parts, part size multiples), which makes them richer than a stream.

## Alternatives considered

- **Separate download and upload types:** simpler to name, but every feature twice, and a third model for copies.
- **Protocols subclassing a base transfer:** each would re-implement parts of retrying, throttling and splitting.
- **Pull-only targets returning a `Stream`:** awkward for HTTP uploads, which pull from a stream.
