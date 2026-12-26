import { expect, test, type Page } from '@playwright/test'
import { galleryJobs, manyJobs, speeds } from './jobs'
import { screenshots, servers, settled } from './servers'

test.use({ baseURL: servers.open })

const row = (page: Page, id: string) => page.locator(`[data-job="${id}"]`)
const group = (page: Page, name: string) => page.getByTestId(`group-${name}`)
// Those that failed alike are one row, and the others each their own
const alone = (jobs: { id: string }[]) => jobs.filter(({ id }) => !id.startsWith('f')).length

// The list is the server's own route, answered here with a transfer in every state and of every type, so they can be seen
// side by side, light and dark
test('a transfer in every state', async ({ page }) => {
  await page.emulateMedia({ colorScheme: 'light' })
  await page.setViewportSize({ width: 1440, height: 900 })
  const jobs = galleryJobs()
  await page.route('**/api/v1/jobs', (route) => route.fulfill({ json: jobs }))
  await page.route('**/api/v1/jobs/speed', (route) => route.fulfill({ json: speeds() }))
  await page.goto('/transfers')
  await expect(page.locator('[data-job]')).toHaveCount(alone(jobs))

  // What needs the user first: why, and what to do about it; several that failed alike together
  const attention = group(page, 'attention')
  await expect(attention.getByRole('heading')).toContainText('Needs attention')
  await expect(attention.locator('[data-job]')).toHaveCount(2)
  await expect(row(page, 'g5')).toContainText('files.example.net · Response required')
  await expect(row(page, 'g8')).toContainText('downloads.example.com · The server has no such file (404).')
  await expect(row(page, 'g8').getByRole('button', { name: 'Retry' })).toBeVisible()
  const alike = page.getByTestId('alike')
  await expect(alike).toContainText('4 transfers failed')
  await expect(alike).toContainText('books.example.org · The server refused the request (429).')
  await alike.getByRole('button', { name: 'Show the transfers' }).click()
  await expect(row(page, 'f3')).toContainText('chapter-03.pdf')
  await alike.getByRole('button', { name: 'Hide the transfers' }).click()

  // What's in progress, of every type: from and to, how fast, how long is left, its parts as its progress
  await expect(group(page, 'in-progress').locator('[data-job]')).toHaveCount(4)
  const first = row(page, 'g1')
  await expect(first).toContainText('Download')
  await expect(first).toContainText(/releases\.ubuntu\.com\s*downloads/)
  await expect(first).toContainText('12.4 MB/s')
  await expect(first).toContainText('6 min 10 s left')
  await expect(first).toContainText('1.2 GB of 5.8 GB')
  await expect(first.getByRole('progressbar')).toHaveAttribute('aria-valuenow', '20')
  await expect(first.getByRole('progressbar').locator('> *')).toHaveCount(8)
  await expect(row(page, 'g2')).toContainText('Upload')
  await expect(row(page, 'g2')).toContainText(/nas \/ Projects\s*dav\.example\.net/)
  await expect(row(page, 'g3')).toContainText('Preparing')
  await expect(row(page, 'g3').getByRole('progressbar')).not.toHaveAttribute('aria-valuenow')
  await expect(page.getByTestId('speed')).toHaveText(/46\.8\sMB\/s/)
  // The graph says how fast it went at the time that's pointed at: nothing before the first, two minutes in
  const graph = page.getByRole('img', { name: 'Speed over the last 5 minutes' })
  await graph.hover({ position: { x: 15, y: 10 } })
  await expect(group(page, 'in-progress')).toContainText(/0 B\/s\s*4 minutes ago/)
  await graph.hover({ position: { x: 82, y: 10 } })
  await expect(group(page, 'in-progress')).toContainText(/\d MB\/s\s*2 minutes ago/)
  await page.mouse.move(0, 0)

  // What waits: its turn, a time, or the user's word
  await expect(group(page, 'queue')).toContainText('2 GB remaining')
  await expect(row(page, 'g4')).toContainText('Queued')
  await expect(row(page, 'g4')).toContainText('820 MB')
  await expect(row(page, 'g4').getByRole('progressbar')).toHaveCount(0)
  await expect(row(page, 'g10')).toContainText('Retries in 25 minutes')
  await expect(row(page, 'g10').getByTitle("This host's limit is reached.")).toBeVisible()
  await expect(row(page, 'g10').getByRole('button', { name: 'Retry now' })).toBeVisible()
  await expect(row(page, 'g12')).toContainText('Waiting for Films')
  await expect(row(page, 'g12').getByTitle("Location Films is unavailable: 10.0.0.2:/films isn't mounted")).toBeVisible()
  await expect(row(page, 'g12').getByRole('button', { name: 'Retry now' })).toBeVisible()
  await expect(row(page, 'g6')).toContainText('Paused at 42%')

  // What's over, without a progress bar, one that's shared on with how that goes
  await expect(row(page, 'g7')).toContainText('3 minutes ago')
  await expect(row(page, 'g7').getByRole('img', { name: 'Copy' })).toBeVisible()
  await expect(row(page, 'g11')).toContainText('Seeding')
  await expect(group(page, 'completed').getByRole('progressbar')).toHaveCount(0)
  await expect(page).toHaveTitle(/^\(4\) Naqel – \d+%$/)

  for (const colorScheme of ['light', 'dark'] as const) {
    await page.emulateMedia({ colorScheme })
    await settled(page)
    await page.screenshot({ path: `${screenshots}/states-${colorScheme}.png`, fullPage: true })
  }
})

// More than the page has room for: the first of each group, one line each, and all of one group by itself
test('of a long list the page shows the first of each group, and one group with all of its', async ({ page }) => {
  await page.setViewportSize({ width: 1440, height: 900 })
  const jobs = manyJobs()
  await page.route('**/api/v1/jobs', (route) => route.fulfill({ json: jobs }))
  await page.goto('/transfers')

  const counts = { attention: 26, 'in-progress': 14, queue: 40, completed: 60 }
  for (const [name, count] of Object.entries(counts)) {
    await expect(group(page, name)).toContainText(String(count))
  }
  // Their words differ, by the file's name, so the kind of failure says what they have in common
  await expect(page.getByTestId('alike')).toContainText('books.example.org · Too many requests')
  await expect(group(page, 'in-progress').locator('[data-job]')).toHaveCount(10)
  await expect(group(page, 'queue').locator('[data-job]')).toHaveCount(5)
  await expect(group(page, 'completed').locator('[data-job]')).toHaveCount(5)
  await settled(page)
  await page.screenshot({ path: `${screenshots}/transfers-many.png`, fullPage: true })

  await group(page, 'completed').getByRole('link', { name: 'Show all 60' }).click()
  await expect(page).toHaveURL(/\/transfers\?group=completed$/)
  // All of its, in a table that draws those in view
  await expect(page.getByRole('table', { name: 'Completed' })).toHaveAttribute('aria-rowcount', '61')
  await expect(page.locator('[data-job]').first()).toContainText('song-0.flac')
  const groups = page.getByTestId('groups')
  await expect(groups.getByRole('link', { name: /^Completed/ })).toHaveAttribute('aria-current', 'page')
  await expect(groups.getByRole('link', { name: 'Queue 40' })).toBeVisible()
  await groups.getByRole('link', { name: 'Overview' }).click()
  await expect(page.getByTestId('groups')).toHaveCount(0)
  await expect(group(page, 'attention')).toBeVisible()
})

// The same rows in Arabic, right to left, where a link or a path in a line keeps its own direction (NFR-USA-08)
test('a transfer in every state, in Arabic', async ({ browser }) => {
  const page = await browser.newPage({ locale: 'ar', baseURL: servers.open, viewport: { width: 1440, height: 900 } })
  const jobs = galleryJobs()
  await page.route('**/api/v1/jobs', (route) => route.fulfill({ json: jobs }))
  await page.goto('/transfers')

  await expect(page.locator('[data-job]')).toHaveCount(alone(jobs))
  await expect(page.locator('html')).toHaveAttribute('dir', 'rtl')
  await expect(row(page, 'g4')).toContainText('في قائمة الانتظار')
  await expect(row(page, 'g6')).toContainText('42')
  await expect(row(page, 'g10')).toContainText('خلال 25 دقيقة')
  // From is at the line's start, on the right, and a place keeps its own direction
  const [from, to] = await Promise.all(['nas / Projects', 'dav.example.net'].map((text) => row(page, 'g2').getByText(text).boundingBox()))
  expect(from!.x).toBeGreaterThan(to!.x)
  // And the side bar on the right
  const side = await page.getByRole('navigation', { name: 'الأقسام' }).boundingBox()
  expect(side!.x).toBeGreaterThan((page.viewportSize()!.width - side!.width) / 2)
  await expect(page).toHaveTitle(/Naqel/)

  await settled(page)
  await page.screenshot({ path: `${screenshots}/states-arabic.png`, fullPage: true })
  await page.close()
})

// And in German, whose words are long: a row's state, its line and the groups' headings still fit
test('a transfer in every state, in German', async ({ browser }) => {
  const page = await browser.newPage({ locale: 'de-DE', baseURL: servers.open })
  const jobs = galleryJobs()
  await page.route('**/api/v1/jobs', (route) => route.fulfill({ json: jobs }))
  await page.goto('/transfers')

  await expect(page.locator('[data-job]')).toHaveCount(alone(jobs))
  await expect(page.locator('html')).toHaveAttribute('lang', 'de')
  await expect(row(page, 'g1')).toContainText('1,2 GB von 5,8 GB')
  await expect(row(page, 'g1')).toContainText('12,4 MB/s')
  await expect(row(page, 'g1')).toContainText('noch 6 Min. 10 Sek.')
  await expect(row(page, 'g4')).toContainText('In der Warteschlange')
  await expect(row(page, 'g5')).toContainText('Antwort erforderlich')
  await expect(row(page, 'g10')).toContainText('Erneuter Versuch in 25 Minuten')
  await expect(page.getByTestId('speed')).toHaveText(/46,8\sMB\/s/)
  // Nothing scrolls sideways, and no text is cut
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(page.viewportSize()!.width)

  await settled(page)
  await page.screenshot({ path: `${screenshots}/states-german.png`, fullPage: true })
  await page.close()
})

// On a phone the same, with the filters behind buttons, and the details over the page
test('a transfer in every state, on a phone', async ({ page }) => {
  await page.setViewportSize({ width: 390, height: 844 })
  const jobs = galleryJobs()
  await page.route('**/api/v1/jobs', (route) => route.fulfill({ json: jobs }))
  await page.goto('/transfers')

  await expect(page.locator('[data-job]')).toHaveCount(alone(jobs))
  await expect(row(page, 'g1')).toContainText('12.4 MB/s')
  // A name too long for the row keeps its end, with its extension
  const [end, button] = await Promise.all([row(page, 'g9').getByText('-2026-part2.zip', { exact: true }), row(page, 'g9').getByRole('button', { name: 'Pause' })].map((each) => each.boundingBox()))
  expect(end!.x + end!.width).toBeLessThanOrEqual(button!.x)
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(390)
  await settled(page)
  await page.screenshot({ path: `${screenshots}/states-phone.png`, fullPage: true })

  await page.getByRole('button', { name: 'Filter by name' }).click()
  await page.getByRole('textbox', { name: 'Filter by name' }).fill('chapter-02')
  await expect(page.locator('[data-job]')).toHaveCount(1)
  await page.getByRole('textbox', { name: 'Filter by name' }).fill('')
  await page.getByTestId('filters').click()
  await page.getByTestId('type').click()
  await page.getByRole('option', { name: 'Upload' }).click()
  await expect(page.locator('[data-job]')).toHaveCount(1)
  await page.keyboard.press('Escape')

  await row(page, 'g2').getByRole('button', { name: 'quarterly-report.zip' }).click()
  await expect(page.getByRole('dialog', { name: 'quarterly-report.zip' })).toBeVisible()
  await settled(page)
  await page.screenshot({ path: `${screenshots}/details-phone.png` })
})
