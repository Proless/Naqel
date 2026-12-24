import { expect, test, type APIRequestContext } from '@playwright/test'
import { ensureLocations, screenshots, servers, settled } from './servers'

// FR-RES: which resolver gets a link, and torrent files of the user's own device
test.use({ baseURL: servers.actions })

type Job = { id: string; reference: string; resolver: string; engine: string }
const jobsOf = async (request: APIRequestContext) => (await (await request.get('/api/v1/jobs')).json()) as Job[]
const settingsOf = async (request: APIRequestContext) => (await (await request.get('/api/v1/settings')).json()) as { resolverOrder: string[] }

test.beforeEach(async ({ request }) => {
  await ensureLocations(request)
  for (const job of await jobsOf(request)) await request.delete(`/api/v1/jobs/${job.id}`)
})

test('the order of the resolvers is changed in the settings, and says who gets a link', async ({ page, request }) => {
  const before = await settingsOf(request)
  try {
    await page.goto('/settings/transfers')
    const order = page.getByTestId('resolver-order')
    await expect(order.getByRole('listitem').first()).toBeVisible()
    const titles = async () => (await order.locator('[data-resolver]').evaluateAll((items) => items.map((item) => item.getAttribute('data-resolver')!)))
    const first = await titles()
    expect(first.at(-1)).toBe('naqel')
    expect(first).toEqual(expect.arrayContaining(['bittorrent', 'ytdlp', 'real-debrid']))
    await settled(page)
    await order.screenshot({ path: `${screenshots}/resolver-order.png` })

    // Direct above yt-dlp takes its links from it
    const find = async () => ((await (await request.post('/api/v1/resolvers/find', { data: { links: ['https://www.youtube.com/watch?v=jNQXAC9IVRw'] } })).json()) as { automatic: string }[])[0]!.automatic
    expect(await find()).toBe('ytdlp')
    for (let place = first.indexOf('ytdlp'); place < first.length - 1; place++) {
      await order.getByRole('button', { name: 'Move down: yt-dlp' }).click()
      await expect.poll(async () => (await titles()).indexOf('ytdlp')).toBe(place + 1)
    }
    await expect(order.getByRole('button', { name: 'Move down: yt-dlp' })).toBeDisabled()
    expect((await settingsOf(request)).resolverOrder.at(-1)).toBe('ytdlp')
    expect(await find()).toBe('naqel')
  } finally {
    await request.put('/api/v1/settings', { data: before })
  }
})

test("a torrent file of this device is kept with the server, and any other isn't", async ({ page, request }) => {
  const torrent = Buffer.concat([Buffer.from('d4:infod6:lengthi5e4:name9:notes.txt12:piece lengthi16384e6:pieces20:'), Buffer.alloc(20, 7), Buffer.from('ee')])
  await page.goto('/transfers')
  await page.getByRole('button', { name: /^New\b/ }).click()
  const dialog = page.getByRole('dialog', { name: 'New transfer' })
  await dialog.getByRole('combobox', { name: 'Save to' }).click()
  await page.getByRole('option', { name: /e2e-out/ }).click()
  await dialog.getByTestId('torrent-files').setInputFiles({ name: 'photos.zip', mimeType: 'application/zip', buffer: Buffer.from('PK') })
  await expect(dialog.getByRole('alert')).toHaveText('Nothing can open photos.zip. Install a plugin for such files, then try again')

  await dialog.getByTestId('torrent-files').setInputFiles({ name: 'my notes.torrent', mimeType: 'application/x-bittorrent', buffer: torrent })
  await expect(dialog.getByLabel('Links')).toHaveValue(/^location:\/\/from-your-device\/[0-9a-f]+\/my%20notes\.torrent$/)
  await expect(dialog.getByRole('alert')).toHaveCount(0)
  const card = dialog.locator('[data-link]')
  await expect(card).toContainText('notes.txt')
  await expect(card.getByRole('combobox', { name: 'Resolver' })).toContainText('BitTorrent')
  await expect(dialog.getByRole('group', { name: 'Resolver' }).getByRole('tab')).toHaveText(['Automatic', 'BitTorrent', 'Real-Debrid', 'Direct'])
  await settled(page)
  await page.screenshot({ path: `${screenshots}/new-torrent-file.png` })
  await dialog.getByRole('button', { name: 'Add download' }).click()

  await expect(dialog).toHaveCount(0)
  await expect.poll(async () => (await jobsOf(request)).map((job) => [job.resolver, job.engine])).toEqual([['bittorrent', 'bittorrent']])
})
