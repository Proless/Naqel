# 0021. Plugins load and unload while Naqel runs, and can be turned off

- **Status:** Accepted
- **Date:** 2026-12-06
- **Requirements:** FR-PLG-02, FR-PLG-10, FR-PLG-11

## Context

Plugins load when Naqel starts, each in its own load context ([ADR-0006](0006-plugins-from-nuget-in-their-own-load-context.md)), and what they register is handed to the engine and the job manager once. Installing, updating or removing one therefore waited for a restart, which on a server means restarting the container, and on the desktop closing the app with its downloads. Plugins should come and go while Naqel runs, like the rest of what the user sets up, without breaking a job that uses one.

## Decision

- **Load contexts that can unload,** each plugin's assemblies read from its files into memory, so no file stays in use and a plugin's folder can be replaced or deleted at once. A plugin with native libraries is the exception: those files stay in use until the process ends, so replacing or deleting them waits for the next start, as every change did before.
- **What plugins register is live.** The engine's resolvers, the manager's engines, observers and completion steps, the account providers and the storage kinds follow the plugins as they load and unload. A plugin loaded while Naqel runs is used by the jobs that start after it; locations of its storage kinds, and jobs of its engine, work again.
- **A running job keeps the plugins it uses.** Naqel records which plugins a job's run used: its engine, the resolvers that resolved its links and destinations, and the plugins whose storage its locations are in. Removing, updating or turning off a plugin that a running job uses is refused, naming the jobs, until they're paused or done.
- **Plugins can be turned off,** keeping their files, settings, data and accounts, and turned on again, at once. Naqel keeps which plugins are off.

## Consequences

- Installing, updating and removing take effect at once, on the desktop and the server; the web UI's restart banner is left for native libraries.
- The engine and the manager get registries that change while they run, and record what each job's run used.
- Unloading a plugin releases its memory only once nothing refers to its objects any more; a plugin that keeps a reference alive, such as a static event handler of Naqel's, stays in memory until the next start, but its folder can still change.
- A plugin's assemblies have no file location (`Assembly.Location` is empty), which a plugin must not rely on.
- A paused job whose plugin is removed continues once the plugin is back; until then, resuming it fails, saying the plugin is missing.

## Alternatives considered

- **Keeping changes for the next start:** what the user asked to change.
- **Pausing the jobs that use a plugin, swapping it, and resuming them:** no waiting, but a job can lose what its plugin held, such as a session, and the user didn't ask to pause it.
- **Plugins in separate processes,** killed and started again: clean unloading, but every contract would need a protocol between processes (ADR-0006).
