/** The servers the tests run against, which deploy/docker/e2e-web.sh starts. */
export const servers = {
  open: process.env.NAQEL_OPEN ?? 'http://localhost:8080',
  // Like open, for the tests that add, pause and remove downloads, so they don't change what the others see
  actions: process.env.NAQEL_ACTIONS ?? 'http://localhost:8083',
  protected: process.env.NAQEL_PROTECTED ?? 'http://localhost:8081',
  // A server without a password that a test gives one, so it's used by that test only
  fresh: process.env.NAQEL_FRESH ?? 'http://localhost:8082',
  // A server without a password, with the HTTP plugin installed and loaded
  plugins: process.env.NAQEL_PLUGINS ?? 'http://localhost:8084',
  password: process.env.NAQEL_PASSWORD ?? 'e2e-password',
  // Folders in the open server's container: one with a file in it, and one to save to
  input: '/e2e/in',
  output: '/e2e/out',
}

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

/** Makes the image's own feed the catalog's only source, so searching it needs nothing from the internet. */
export async function feedOnly(request: import('@playwright/test').APIRequestContext): Promise<void> {
  const settings = (await (await request.get('/api/v1/settings')).json()) as { pluginSources: string[] }
  const sources = settings.pluginSources.filter((source) => source.startsWith('/'))
  const saved = await request.put('/api/v1/settings', { data: { ...settings, pluginSources: sources } })
  if (!saved.ok()) {
    throw new Error(`Setting the plugin sources failed: ${saved.status()} ${await saved.text()}`)
  }
}
