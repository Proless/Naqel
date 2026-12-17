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
const video = job('v1', 'Transferring', 'https://www.youtube.com/watch?v=jNQXAC9IVRw', 'Me at the zoo.webm', 2e5, 5e5, 1e5, { engine: 'ytdlp', settings: { quality: '720' } })
const jobs = [
  { ...torrent, progress: { ...torrent.progress, facts: torrentFacts } },
  job('h1', 'Transferring', 'https://example.test/file.iso', 'file.iso', 100e6, 800e6, 5e6),
  video,
]
const quality = {
  key: 'quality',
  title: 'Quality',
  kind: 'Choice',
  description: "Which of the video's formats to download",
  choices: ['best', '1080', '720', 'audio', 'ask'],
  choiceTitles: { best: 'Best', '1080': 'Up to 1080p', '720': 'Up to 720p', audio: 'Audio only', ask: 'Ask each time' },
}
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
    jobSettings: [],
  },
  {
    name: 'ytdlp',
    title: 'Video',
    pluginId: 'Naqel.Plugin.YtDlp',
    capabilities: { pause: true, jobLimits: true, engineLimits: false, deleteData: true, seeding: false, anyLink: true },
    facts: [],
    jobSettings: [quality],
  },
  { name: 'naqel', title: 'Direct', pluginId: null, capabilities: { pause: true, jobLimits: true, engineLimits: true, deleteData: true, seeding: false }, facts: [], jobSettings: [] },
]

test.beforeEach(async ({ page }) => {
  await page.route('**/api/v1/jobs', (route) => route.fulfill({ json: jobs }))
  await page.route('**/api/v1/engines', (route) => route.fulfill({ json: engines }))
})

test("every engine's transfers are in one list, each with what its engine says about it", async ({ page }) => {
  await page.goto('/transfers')
  await expect(page.locator('[data-job]')).toHaveCount(3)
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
  await expect(page.locator('[data-job]')).toHaveCount(3)
})

test("New sends links to an engine chosen for any link, with the transfer's own settings, which its details show", async ({ page }) => {
  const posted: unknown[] = []
  await page.route('**/api/v1/jobs', (route) => {
    if (route.request().method() !== 'POST') return route.fulfill({ json: jobs })
    posted.push(route.request().postDataJSON())
    return route.fulfill({ status: 201, json: video })
  })
  await page.goto('/transfers')
  await page.locator('[data-job="v1"]').getByRole('button', { name: 'Me at the zoo.webm', exact: true }).click()
  await expect(page.getByTestId('details').locator('[data-setting="quality"]')).toHaveText('Up to 720p')
  await page.keyboard.press('Escape')

  await page.getByRole('button', { name: /^New\b/ }).click()
  const dialog = page.getByRole('dialog', { name: 'New transfer' })
  await dialog.getByLabel('Links').fill('https://example.test/talk.html')
  await dialog.getByRole('combobox', { name: 'Save to' }).click()
  await page.getByRole('option', { name: /downloads/ }).click()
  // Chosen automatically, each engine's settings say which they're for, and are as in its settings until chosen
  const engine = dialog.getByRole('combobox', { name: 'Engine' })
  await expect(engine).toContainText('Automatic')
  const qualityField = dialog.locator('[data-setting="ytdlp.quality"]')
  await expect(qualityField).toContainText('As in the settings')
  await expect(dialog).toContainText('When Video runs the transfer.')
  await engine.click()
  await expect(page.getByRole('option')).toHaveText(['Automatic', 'Video'])
  await page.getByRole('option', { name: 'Video' }).click()
  await expect(dialog).toContainText("Which of the video's formats to download")
  await qualityField.click()
  await page.getByRole('option', { name: 'Audio only' }).click()
  await settled(page)
  await page.screenshot({ path: `${screenshots}/new-video.png` })
  await dialog.getByRole('button', { name: 'Add download' }).click()
  await expect(dialog).toHaveCount(0)
  expect(posted).toEqual([
    expect.objectContaining({ reference: 'https://example.test/talk.html', engine: 'ytdlp', settings: { ytdlp: { quality: 'audio' } } }),
  ])

  // Automatic sends no engine, and no settings while none is chosen
  posted.length = 0
  await page.getByRole('button', { name: /^New\b/ }).click()
  await dialog.getByLabel('Links').fill('https://www.youtube.com/watch?v=jNQXAC9IVRw')
  await dialog.getByRole('combobox', { name: 'Save to' }).click()
  await page.getByRole('option', { name: /downloads/ }).click()
  await dialog.getByRole('button', { name: 'Add download' }).click()
  await expect(dialog).toHaveCount(0)
  expect(posted).toHaveLength(1)
  expect(posted[0]).not.toHaveProperty('engine')
  expect(posted[0]).not.toHaveProperty('settings')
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
    // A transfer's own settings in its plugin's words
    await page.locator('[data-job="v1"]').getByRole('button', { name: 'Me at the zoo.webm', exact: true }).click()
    await expect(page.getByTestId('details')).toContainText('Qualität')
    await expect(page.getByTestId('details').locator('[data-setting="quality"]')).toHaveText('Bis 720p')
    await page.keyboard.press('Escape')

    await page.goto('/plugins')
    const bittorrent = page.getByTestId('plugins').locator('[data-plugin="Naqel.Plugin.BitTorrent"]')
    await expect(bittorrent.getByTestId('plugin-status')).toHaveText('Port 6881 · DHT-Knoten 212')
    await expect(bittorrent).toContainText('Lädt Magnet-Links und Torrent-Dateien über BitTorrent herunter')
    await bittorrent.getByRole('link', { name: 'Einstellungen' }).click()
    const panel = page.getByTestId('plugin-settings')
    await expect(panel.getByText('Seeding-Verhältnis')).toBeVisible()
    await expect(panel).toContainText('Lädt Magnet-Links und Torrent-Dateien')
    await expect(panel.getByText('Lokale Peer-Erkennung')).toBeVisible()
    await settled(page)
    await page.screenshot({ path: `${screenshots}/plugin-settings-german.png` })

    await page.goto('/locations')
    await expect(page.locator('[data-location="downloads"]')).toContainText('Ordner')
  })
})
