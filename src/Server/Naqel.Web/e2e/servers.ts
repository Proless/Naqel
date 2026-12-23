/** The servers the tests run against, which deploy/docker/e2e-web.sh starts. */
export const servers = {
  open: process.env.NAQEL_OPEN ?? 'http://localhost:8080',
  // Like open, for the tests that add, pause and remove downloads, so they don't change what the others see
  actions: process.env.NAQEL_ACTIONS ?? 'http://localhost:8083',
  protected: process.env.NAQEL_PROTECTED ?? 'http://localhost:8081',
  // A server without a password that a test gives one, so it's used by that test only
  fresh: process.env.NAQEL_FRESH ?? 'http://localhost:8082',
  // A server without a password, whose plugins only the plugin tests change
  plugins: process.env.NAQEL_PLUGINS ?? 'http://localhost:8084',
  password: process.env.NAQEL_PASSWORD ?? 'e2e-password',
  // An SSH server with SFTP, its user me signing in with the password secret or this private key, its host key's fingerprint this
  sftp: process.env.NAQEL_SFTP ?? 'localhost',
  sftpKey: process.env.NAQEL_SFTP_KEY ?? '',
  sftpHostKey: process.env.NAQEL_SFTP_HOST_KEY ?? '',
  // Folders in the open server's container: one with a file in it, and one to save to
  input: '/e2e/in',
  output: '/e2e/out',
}

/** Where screenshots for people to look at go, as well as the failures'. */
/** The plugins that come with Naqel with a page of their own in Settings, by name: all but WebDAV and SFTP, which have nothing to set. */
export const pluginPages = ['BitTorrent', 'Gotify', 'HTTP', 'ntfy', 'Real-Debrid', 'Webhook', 'yt-dlp']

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

/** Leaves the catalog only the plugins that come with the image, its first source, so searching needs no internet. */
export async function feedOnly(request: import('@playwright/test').APIRequestContext): Promise<void> {
  const settings = (await (await request.get('/api/v1/settings')).json()) as Record<string, unknown>
  const saved = await request.put('/api/v1/settings', { data: { ...settings, pluginSources: [] } })
  if (!saved.ok()) {
    throw new Error(`Setting the plugin sources failed: ${saved.status()} ${await saved.text()}`)
  }
}

/** Naqel's design, scheme and language on a server, as Settings changes them; a test that changes them puts them back after. */
export async function setAppearance(
  request: import('@playwright/test').APIRequestContext,
  appearance: { design?: string; scheme?: string; language?: string | null },
): Promise<void> {
  const settings = (await (await request.get('/api/v1/settings')).json()) as Record<string, unknown>
  const changed = await request.put('/api/v1/settings', { data: { ...settings, ...appearance } })
  if (!changed.ok()) {
    throw new Error(`Setting the appearance failed: ${changed.status()} ${await changed.text()}`)
  }
}

/** Shows a page in a design and scheme without changing the server's settings, for screenshots of every design. */
export async function showIn(page: import('@playwright/test').Page, design: string, scheme = 'System'): Promise<void> {
  await page.route('**/api/v1/settings', async (route) => {
    if (route.request().method() !== 'GET') return route.continue()
    const settings = (await (await route.fetch()).json()) as Record<string, unknown>
    await route.fulfill({ json: { ...settings, design, scheme } })
  })
}
