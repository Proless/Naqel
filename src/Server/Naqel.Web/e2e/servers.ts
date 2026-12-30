/** How many tests run at once, each worker on an open and an actions server of its own, so no test sees another's changes. */
export const workers = Number(process.env.NAQEL_WORKERS ?? 1)

const ofWorker = (address: string, worker = process.env.TEST_PARALLEL_INDEX ?? '0') => address.replace('{worker}', worker)
const open = process.env.NAQEL_OPEN ?? 'http://localhost:8080'
const actions = process.env.NAQEL_ACTIONS ?? 'http://localhost:8083'

/** The servers a test runs against, which the environment names. Those that aren't a worker's own are one spec's. */
export const servers = {
  open: ofWorker(open),
  // Like open, for the tests that add, pause and remove downloads, so they don't change what the others see
  actions: ofWorker(actions),
  protected: process.env.NAQEL_PROTECTED ?? 'http://localhost:8081',
  // A server without a password that a test gives one, so it's used by that test only
  fresh: process.env.NAQEL_FRESH ?? 'http://localhost:8082',
  // A server without a password, whose plugins only the plugin tests change
  plugins: process.env.NAQEL_PLUGINS ?? 'http://localhost:8084',
  // The folder of a plugin that loads, to install as the user's own
  ownPlugin: process.env.NAQEL_OWN_PLUGIN ?? 'own-plugin',
  password: process.env.NAQEL_PASSWORD ?? 'e2e-password',
  // An SSH server with SFTP, its user me signing in with the password secret or this private key, its host key's fingerprint this
  sftp: process.env.NAQEL_SFTP ?? 'localhost',
  sftpKey: process.env.NAQEL_SFTP_KEY ?? '',
  sftpHostKey: process.env.NAQEL_SFTP_HOST_KEY ?? '',
  // A Samba server, its user me signing in with the password secret, with the share media, and sealed, the same encrypted
  smb: process.env.NAQEL_SMB ?? 'localhost',
  // Apache as a WebDAV server, without a password
  webdav: process.env.NAQEL_WEBDAV ?? 'http://localhost:8085',
  // Folders in the open server's container: one with a file in it, and one to save to
  input: '/e2e/in',
  output: '/e2e/out',
}

/** Every server, for all workers. */
export const allServers = [
  ...Array.from({ length: workers }, (_, worker) => [ofWorker(open, String(worker)), ofWorker(actions, String(worker))]).flat(),
  servers.protected,
  servers.fresh,
  servers.plugins,
]

/** Where screenshots for people to look at go, as well as the failures'. */
export const screenshots = `${process.env.NAQEL_RESULTS ?? 'test-results'}/screenshots`

/** Waits until what animates once (a dialog opening, a drawer sliding in) has finished, before a screenshot. */
export async function settled(page: import('@playwright/test').Page): Promise<void> {
  await page.evaluate(() =>
    Promise.all(
      document
        .getAnimations()
        .filter((animation) => animation.effect?.getComputedTiming().iterations !== Infinity)
        .map((animation) => animation.finished.catch(() => undefined)),
    ),
  )
}

/** The storage locations the tests copy between, added once per server. */
export async function ensureLocations(request: import('@playwright/test').APIRequestContext): Promise<void> {
  for (const [name, path] of [['e2e-in', servers.input], ['e2e-out', servers.output]]) {
    const added = await request.post('/api/v1/locations', { data: { name, kind: 'folder', settings: { path } } })
    if (!added.ok() && added.status() !== 409) {
      throw new Error(`Adding ${name} failed: ${added.status()} ${await added.text()}`)
    }
  }
}

/** Leaves the catalog only the plugins that come with Naqel, its first source, so searching needs no internet. */
export async function feedOnly(request: import('@playwright/test').APIRequestContext): Promise<void> {
  const settings = (await (await request.get('/api/v1/settings')).json()) as Record<string, unknown>
  const saved = await request.put('/api/v1/settings', { data: { ...settings, pluginSources: [] } })
  if (!saved.ok()) {
    throw new Error(`Setting the plugin sources failed: ${saved.status()} ${await saved.text()}`)
  }
}

/** Naqel's scheme and language on a server, as Settings changes them; a test that changes them puts them back after. */
export async function setAppearance(
  request: import('@playwright/test').APIRequestContext,
  appearance: { scheme?: string; language?: string | null },
): Promise<void> {
  const settings = (await (await request.get('/api/v1/settings')).json()) as Record<string, unknown>
  const changed = await request.put('/api/v1/settings', { data: { ...settings, ...appearance } })
  if (!changed.ok()) {
    throw new Error(`Setting the appearance failed: ${changed.status()} ${await changed.text()}`)
  }
}
