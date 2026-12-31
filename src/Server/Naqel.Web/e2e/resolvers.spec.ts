import { expect, test, type APIRequestContext } from '@playwright/test'
import { ensureLocations, screenshots, servers, settled } from './servers'

// Which resolver gets a link, and torrent files of the user's own device
test.use({ baseURL: servers.actions })

type Transfer = { id: string; reference: string; resolver: string; engine: string }
const transfersOf = async (request: APIRequestContext) => (await (await request.get('/api/v1/transfers')).json()) as Transfer[]
const settingsOf = async (request: APIRequestContext) => (await (await request.get('/api/v1/settings')).json()) as { resolverOrder: string[] }

test.beforeEach(async ({ request }) => {
  await ensureLocations(request)
  for (const transfer of await transfersOf(request)) await request.delete(`/api/v1/transfers/${transfer.id}`)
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
