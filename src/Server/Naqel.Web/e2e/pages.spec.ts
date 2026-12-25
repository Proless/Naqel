import { expect, test, type Page } from '@playwright/test'
import { screenshots, servers, settled } from './servers'

// A plugin's pages in the side bar, as yt-dlp's search: the page as its plugin shows it, without the internet, and a
// search through to New, the plugin's answers given here
test.use({ baseURL: servers.open })

const search = '/pages/Naqel.Plugin.YtDlp/search'
const picture = 'iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg=='
const query = { key: 'query', title: 'Search for', kind: 'Text', description: null, default: '', choices: [], choiceTitles: {}, choiceFacts: {}, multiple: false, visibleWhen: null, required: false, multiline: false, group: null }
const buttons = { type: 'actions', actions: [{ key: 'search', title: 'Search', kind: 'Primary' }] }
const text = (number: number | null, value: string | null = null) => ({ number, text: value })
const found = (id: string, title: string, channel: string, seconds: number, views: number, image = true) => ({
  id: `https://www.youtube.com/watch?v=${id}`,
  cells: [text(null, title), text(null, channel), text(seconds), text(views)],
  image: image ? picture : '',
  imageType: image ? 'image/png' : null,
})
const results = {
  type: 'table',
  key: 'results',
  title: 'Videos found',
  empty: 'No video was found.',
  columns: [
    { key: 'title', title: 'Video', kind: 'Text' },
    { key: 'channel', title: 'Channel', kind: 'Text' },
    { key: 'duration', title: 'Duration', kind: 'Duration' },
    { key: 'views', title: 'Views', kind: 'Count' },
  ],
  rows: [
    found('f0', 'Cats at the window, and what they see all day long', 'A channel', 212, 1_234_567),
    found('f1', 'Dogs', 'Someone', 61, 89),
    found('f2', 'Without a picture', 'Nobody', 5, 1, false),
  ],
  actions: [{ key: 'download', title: 'Download', kind: 'Secondary' }],
}
const view = (blocks: object[]) => ({ title: null, image: '', imageType: null, facts: [], blocks, refreshOn: [] })

type Asked = { action: string | null; row: string | null; values: Record<string, string> }

// The search as yt-dlp's would answer it: the page, what it found for what's typed, and a video handed over
async function answerSearch(page: Page): Promise<Asked[]> {
  const asked: Asked[] = []
  await page.route(`**/api/v1/plugins/Naqel.Plugin.YtDlp/pages/search`, (route) => {
    const request = route.request().postDataJSON() as Asked
    asked.push(request)
    if (request.action === 'download') return route.fulfill({ json: { view: null, links: [request.row], message: null } })
    const field = { ...query, default: request.values.query ?? '' }
    return route.fulfill({
      json: { view: view(request.action === 'search' ? [{ type: 'fields', fields: [field] }, buttons, results] : [{ type: 'fields', fields: [field] }, buttons]), links: [], message: null },
    })
  })
  // New looks at the link it's handed
  await page.route('**/api/v1/jobs/inspect', (route) =>
    route.fulfill({ json: { resolver: 'ytdlp', view: { ...view([]), title: 'Cats at the window', facts: [{ key: 'duration', title: 'Duration', kind: 'Duration', number: 212 }] } } }),
  )
  return asked
}

test("yt-dlp's search is a page of its own in the side bar, under Main, as its plugin shows it", async ({ page }) => {
  await page.goto('/transfers')
  const sections = page.getByRole('navigation', { name: 'Sections' })
  await sections.getByRole('link', { name: 'Search videos', exact: true }).click()
  await expect(page).toHaveURL(new RegExp(`${search}$`))
  await expect(page.getByRole('heading', { name: 'Search videos', level: 1 })).toBeVisible()
  await expect(page).toHaveTitle('Search videos – Naqel')
  await expect(sections.getByRole('link', { name: 'Search videos', exact: true })).toHaveAttribute('aria-current', 'page')
  const shown = page.getByTestId('plugin-page')
  await expect(page.getByText('Find videos on YouTube, and download those you choose.')).toBeVisible()
  await expect(shown).toContainText('yt-dlp searches YouTube')
  await expect(shown.getByRole('textbox', { name: 'Search for' })).toBeVisible()

  // Nothing typed, the plugin says what's missing, and nothing's searched
  await shown.getByRole('textbox', { name: 'Search for' }).press('Enter')
  await expect(page.locator('[data-slot="title"]', { hasText: 'Search' })).toBeVisible()
  await expect(page.locator('[data-slot="description"]', { hasText: 'Failed: Type what to search for' })).toBeVisible()
  await expect(shown.getByRole('button', { name: 'Search' })).toBeEnabled()

  // It's there when the page is opened at its address
  await page.goto(search)
  await expect(page.getByRole('heading', { name: 'Search videos', level: 1 })).toBeVisible()
  await settled(page)
  await page.screenshot({ path: `${screenshots}/plugin-page.png` })
})

test("a search shows what's found, each with its picture, and Download hands a video to New, leaving the page as it was", async ({ page }) => {
  const asked = await answerSearch(page)
  await page.goto(search)
  const shown = page.getByTestId('plugin-page')
  await shown.getByRole('textbox', { name: 'Search for' }).fill('cats')
  await shown.getByRole('textbox', { name: 'Search for' }).press('Enter')

  const table = shown.locator('[data-table="results"]')
  await expect(table.getByRole('columnheader')).toHaveText(['Video', 'Channel', 'Duration', 'Views', 'Actions'])
  await expect(table.locator('[data-row]')).toHaveCount(3)
  // Its title above its head
  const caption = (await table.locator('caption').boundingBox())!
  expect(caption.y + caption.height).toBeLessThanOrEqual((await table.locator('thead').boundingBox())!.y)
  expect(asked.at(-1)).toEqual({ action: 'search', row: null, values: { query: 'cats' } })
  const first = table.locator('[data-row="https://www.youtube.com/watch?v=f0"]')
  await expect(first.locator('img')).toHaveJSProperty('complete', true)
  await expect(first.locator('[data-column="duration"]')).toHaveText('3 min 32 s')
  await expect(first.locator('[data-column="views"]')).toHaveText('1,234,567')
  await expect(table.locator('[data-row="https://www.youtube.com/watch?v=f2"] img')).toHaveCount(0)
  // What's typed stays
  await expect(shown.getByRole('textbox', { name: 'Search for' })).toHaveValue('cats')
  await settled(page)
  await page.screenshot({ path: `${screenshots}/plugin-page-results.png` })

  await first.getByRole('button', { name: 'Download: Cats at the window, and what they see all day long' }).click()
  expect(asked.at(-1)).toMatchObject({ action: 'download', row: 'https://www.youtube.com/watch?v=f0' })
  const dialog = page.getByRole('dialog', { name: 'New transfer' })
  await expect(dialog.getByLabel('Links')).toHaveValue('https://www.youtube.com/watch?v=f0')
  await expect(dialog.locator('[data-link="https://www.youtube.com/watch?v=f0"]')).toContainText('Cats at the window')
  await settled(page)
  await page.screenshot({ path: `${screenshots}/plugin-page-new.png` })
  await dialog.getByRole('button', { name: 'Cancel' }).click()
  await expect(dialog).toHaveCount(0)
  await expect(table.locator('[data-row]')).toHaveCount(3)

  // The same video again opens New again
  await first.getByRole('button', { name: /^Download/ }).click()
  await expect(page.getByRole('dialog', { name: 'New transfer' }).getByLabel('Links')).toHaveValue('https://www.youtube.com/watch?v=f0')
})

test("on a phone, a video found is below another, its picture beside its title and its button below, and right to left in Arabic", async ({ browser }) => {
  const page = await browser.newPage({ locale: 'ar', baseURL: servers.open, viewport: { width: 375, height: 812 }, colorScheme: 'dark' })
  await answerSearch(page)
  await page.goto(search)
  await expect(page.locator('html')).toHaveAttribute('dir', 'rtl')
  const shown = page.getByTestId('plugin-page')
  // In the plugin's words: its page's title and its field's
  await expect(page.getByRole('heading', { name: 'البحث عن فيديوهات', level: 1 })).toBeVisible()
  await shown.getByRole('textbox', { name: 'البحث عن' }).fill('قطط')
  await shown.getByRole('button', { name: 'بحث', exact: true }).click()
  const first = shown.locator('[data-row="https://www.youtube.com/watch?v=f0"]')
  await expect(first.getByRole('button', { name: /تنزيل/ })).toBeVisible()
  await expect(shown.locator('[data-table="results"]').getByRole('columnheader').first()).toBeHidden()
  // The picture at the row's start, which is its right
  const image = (await first.locator('img').boundingBox())!
  const title = (await first.locator('[data-column="title"] bdi').boundingBox())!
  expect(image.x).toBeGreaterThan(title.x)
  // Nothing wider than the screen
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(375)
  await settled(page)
  await page.screenshot({ path: `${screenshots}/plugin-page-phone-arabic.png`, fullPage: true })
  await page.close()
})
