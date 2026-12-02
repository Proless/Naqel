import { servers } from './servers'

// The servers start with the tests; each one answers /api/info once it's up
export default async function waitForServers(): Promise<void> {
  for (const server of [servers.open, servers.actions, servers.protected, servers.fresh, servers.plugins]) {
    const until = Date.now() + 60_000
    for (;;) {
      try {
        if ((await fetch(`${server}/api/info`)).ok) {
          break
        }
      } catch {
        // Not up yet
      }
      if (Date.now() > until) {
        throw new Error(`The server at ${server} didn't answer`)
      }
      await new Promise((resolve) => setTimeout(resolve, 500))
    }
  }
}
