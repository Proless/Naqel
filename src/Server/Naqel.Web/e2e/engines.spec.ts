import { expect, test } from '@playwright/test'
import { job } from './jobs'
import { screenshots, servers, settled } from './servers'

test.use({ baseURL: servers.open })

// What the engines say as data: about each transfer, in its row and details, and about themselves, on their plugin's
// row; the jobs and the engines' facts are answered here, as a running torrent's would be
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
    pluginId: 'Naqel.Plugin.BitTorrent',
    capabilities: { pause: true, jobLimits: true, engineLimits: true, deleteData: true, seeding: true },
    facts: [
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

test("every engine's transfers are in one list, each with what its engine says about it", async ({ page }) => {
  await page.goto('/transfers')
  await expect(page.locator('[data-job]')).toHaveCount(2)
  // No page of an engine's own: the side bar lists none, and its old address leads to every transfer
  await expect(page.getByRole('navigation', { name: 'Sections' }).getByRole('link', { name: /^BitTorrent/ })).toHaveCount(0)
  const row = page.locator('[data-job="t1"]')
  await expect(row).toContainText('Seeds 4 · Peers 12 · Ratio')

  await row.getByRole('button', { name: 'film.mkv', exact: true }).click()
  const details = page.getByTestId('details')
  await expect(details.locator('[data-fact="peers"]')).toHaveText('12')
  await expect(details.locator('[data-fact="uploaded"]')).toHaveText(/588 MB/)
  await expect(details).toContainText('BitTorrent')
  await settled(page)
  await page.screenshot({ path: `${screenshots}/transfer-facts.png` })

  await page.goto('/transfers/bittorrent')
  await expect(page).toHaveURL(/\/transfers$/)
  await expect(page.locator('[data-job]')).toHaveCount(2)
})

test("what an engine says about itself is on its plugin's row, and Direct, Naqel's own, says nothing", async ({ page }) => {
  await page.goto('/plugins')
  const bittorrent = page.getByTestId('plugins').locator('[data-plugin="Naqel.Plugin.BitTorrent"]')
  await expect(bittorrent.getByTestId('plugin-status')).toHaveText('Port 6881 · DHT nodes 212')
  await expect(page.getByTestId('plugin-status')).toHaveCount(1)
  await settled(page)
  await page.screenshot({ path: `${screenshots}/plugin-status.png` })
})

// What the plugins say comes in the UI's language from their catalogs, which the server serves; Naqel's own
// engine and kind of storage from the UI's
test.describe('in German', () => {
  test.use({ locale: 'de-DE' })

  test("an engine's facts and its plugin's settings are in German, and Direct is Direkt", async ({ page }) => {
    await page.goto('/transfers')
    await expect(page.locator('[data-job="t1"]')).toContainText('Seeds 4 · Peers 12 · Verhältnis 0,42')
    await page.locator('[data-job="h1"]').getByRole('button', { name: 'file.iso', exact: true }).click()
    await expect(page.getByTestId('details')).toContainText('Direkt')
    await page.keyboard.press('Escape')

    await page.goto('/plugins')
    const bittorrent = page.getByTestId('plugins').locator('[data-plugin="Naqel.Plugin.BitTorrent"]')
    await expect(bittorrent.getByTestId('plugin-status')).toHaveText('Port 6881 · DHT-Knoten 212')
    await expect(bittorrent).toContainText('Lädt Magnet-Links und Torrent-Dateien über BitTorrent herunter')
    await bittorrent.getByRole('button', { name: 'Einstellungen' }).click()
    const panel = page.getByTestId('plugin-settings')
    await expect(panel.getByText('Seeding-Verhältnis')).toBeVisible()
    await expect(page.getByRole('dialog')).toContainText('Lädt Magnet-Links und Torrent-Dateien')
    await expect(panel.getByText('Lokale Peer-Erkennung')).toBeVisible()
    await settled(page)
    await page.screenshot({ path: `${screenshots}/plugin-settings-german.png` })

    await page.goto('/locations')
    await expect(page.locator('[data-location="downloads"]')).toContainText('Ordner')
  })
})
