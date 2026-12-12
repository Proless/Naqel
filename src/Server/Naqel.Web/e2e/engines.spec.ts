import { expect, test } from '@playwright/test'
import { job } from './jobs'
import { screenshots, servers, settled } from './servers'

test.use({ baseURL: servers.open })

// A page per engine, with the facts each gives as data (ADR-0024); the jobs and the engines' facts are answered here,
// as a running torrent's would be
const torrentFacts = [
  { key: 'seeds', title: 'Seeds', kind: 'Count', number: 4 },
  { key: 'peers', title: 'Peers', kind: 'Count', number: 12 },
  { key: 'ratio', title: 'Ratio', kind: 'Ratio', number: 0.42 },
  { key: 'uploaded', title: 'Uploaded', kind: 'Bytes', number: 588e6 },
]
const torrent = job('t1', 'Transferring', 'magnet:?xt=urn:btih:abc&dn=film', 'film.mkv', 400e6, 1.4e9, 3e6, { engine: 'bittorrent' })
const jobs = [{ ...torrent, progress: { ...torrent.progress, facts: torrentFacts } }, job('h1', 'Transferring', 'https://example.test/file.iso', 'file.iso', 100e6, 800e6, 5e6)]
const engines = [
  {
    name: 'bittorrent',
    title: 'BitTorrent',
    pluginId: 'Naqel.BitTorrent.Plugin',
    capabilities: { pause: true, jobLimits: true, engineLimits: true, deleteData: true, seeding: true },
    facts: [
      { key: 'download', title: 'Downloading', kind: 'Rate', number: 3e6 },
      { key: 'port', title: 'Port', kind: 'Text', text: '6881' },
      { key: 'dht', title: 'DHT nodes', kind: 'Count', number: 212 },
    ],
  },
  { name: 'naqel', title: 'Direct', pluginId: null, capabilities: { pause: true, jobLimits: true, engineLimits: true, deleteData: true, seeding: false }, facts: [] },
]

test.beforeEach(async ({ page }) => {
  await page.route('**/api/v1/jobs', (route) => route.fulfill({ json: jobs }))
  await page.route('**/api/v1/engines', (route) => route.fulfill({ json: engines }))
})

test("an engine's page shows its transfers and what it says about itself and each of them", async ({ page }) => {
  await page.goto('/transfers')
  await expect(page.locator('[data-job]')).toHaveCount(2)
  // Each engine's entry has its icon, bundled with the UI, as nothing is fetched; one that isn't bundled is drawn empty
  const entry = page.getByRole('navigation', { name: 'Sections' }).getByRole('link', { name: /^BitTorrent/ })
  await expect(entry.locator('svg > *').first()).toBeAttached()
  await entry.click()

  await expect(page).toHaveURL(/\/transfers\/bittorrent$/)
  await expect(page.getByRole('heading', { name: 'BitTorrent', level: 1 })).toBeVisible()
  await expect(page).toHaveTitle(/BitTorrent – Naqel|^\(\d+\) Naqel/)
  const facts = page.getByTestId('engine-facts')
  await expect(facts).toContainText('Port6881')
  await expect(facts).toContainText('DHT nodes212')
  // Only its own transfers, each with what it says about it
  await expect(page.locator('[data-job]')).toHaveCount(1)
  const row = page.locator('[data-job="t1"]')
  await expect(row).toContainText('Seeds 4 · Peers 12 · Ratio')
  await expect(page.getByRole('navigation', { name: 'Sections' }).getByRole('link', { name: /^BitTorrent/ })).toHaveAttribute('aria-current', 'page')
  await settled(page)
  await page.screenshot({ path: `${screenshots}/engine-bittorrent.png` })

  await row.getByRole('button', { name: 'film.mkv', exact: true }).click()
  const details = page.getByTestId('details')
  await expect(details.locator('[data-fact="peers"]')).toHaveText('12')
  await expect(details.locator('[data-fact="uploaded"]')).toHaveText(/588 MB/)
  await expect(details).toContainText('BitTorrent')
})

test("Direct is Naqel's own engine, which says nothing of its own, and an engine that isn't there leads to every transfer", async ({ page }) => {
  await page.goto('/transfers/naqel')
  await expect(page.getByRole('heading', { name: 'Direct', level: 1 })).toBeVisible()
  await expect(page.locator('[data-job]')).toHaveCount(1)
  await expect(page.locator('[data-job="h1"]')).toBeVisible()
  await expect(page.getByTestId('engine-facts')).toHaveCount(0)

  await page.goto('/transfers/nothing-like-it?state=active')
  await expect(page).toHaveURL(/\/transfers\?state=active$/)
  await expect(page.getByRole('heading', { name: 'Transfers', level: 1 })).toBeVisible()
})

// ADR-0028: what the plugins say comes in the UI's language from their catalogs, which the server serves; Naqel's own
// engine and kind of storage from the UI's
test.describe('in German', () => {
  test.use({ locale: 'de-DE' })

  test("an engine's facts and its plugin's settings are in German, and Direct is Direkt", async ({ page }) => {
    await page.goto('/transfers/bittorrent')
    const facts = page.getByTestId('engine-facts')
    await expect(facts).toContainText('DHT-Knoten212')
    await expect(facts).toContainText('Herunterladen')
    await expect(page.locator('[data-job="t1"]')).toContainText('Seeds 4 · Peers 12 · Verhältnis 0,42')
    await expect(page.getByRole('navigation', { name: 'Bereiche' }).getByRole('link', { name: /^Direkt/ })).toBeVisible()

    await page.goto('/plugins')
    const bittorrent = page.getByTestId('plugins').locator('[data-plugin="Naqel.BitTorrent.Plugin"]')
    await expect(bittorrent).toContainText('Lädt Magnet-Links und Torrent-Dateien über BitTorrent herunter')
    await bittorrent.getByRole('button', { name: 'Einstellungen' }).click()
    const panel = page.getByTestId('plugin-settings')
    await expect(panel.getByText('Teilen bis zum Verhältnis')).toBeVisible()
    await expect(page.getByRole('dialog')).toContainText('Lädt Magnet-Links und Torrent-Dateien')
    await expect(panel.getByText('Lokale Peer-Erkennung')).toBeVisible()
    await settled(page)
    await page.screenshot({ path: `${screenshots}/plugin-settings-german.png` })

    await page.goto('/locations')
    await expect(page.locator('[data-location="downloads"]')).toContainText('Ordner')
  })
})
