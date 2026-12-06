# 0006. Plugins from NuGet feeds, each in its own load context

- **Status:** Accepted; that changes take effect on the next start is superseded by [ADR-0021](0021-plugins-load-and-unload-while-naqel-runs.md)
- **Date:** 2026-12-01 (recorded; decided in phase 3)
- **Requirements:** FR-PLG-01 to FR-PLG-08, NFR-SEC-05

## Context

Protocols, sites, services and engines come as plugins, written by others too, and installed by the user. They bring their own libraries, sometimes in versions that clash with each other's, and they must not break Naqel when they fail.

## Decision

Plugins are NuGet packages tagged `naqel-plugin`, found by a catalog on the NuGet sources the user adds. A package carries a manifest (`naqel-plugin.json`) with the plugin contract's version, and every assembly it needs in a `plugin/` folder. Each plugin loads in its own `AssemblyLoadContext`, with `Naqel.Core` and `Naqel.Plugins` always Naqel's own. Installs, updates and removals take effect on the next start.

## Consequences

- Plugins can bring different versions of the same library.
- A plugin built for another contract is refused before its code runs; one that fails to load is left out with a reason the UIs show.
- A plugin runs with Naqel's rights; only the user installs them, from sources the user added.
- Changes wait for a restart, as loaded assemblies stay in use.

## Alternatives considered

- **Plugins as folders copied by hand:** no catalog, no versions, no compatibility check.
- **Plugins in separate processes:** stronger isolation, but every contract would need a protocol between processes; the engine contract still allows engines out of process.
