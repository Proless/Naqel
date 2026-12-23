import { expect, test } from '@playwright/test'
import { galleryJobs } from './jobs'
import { screenshots, servers, settled, showIn } from './servers'

test.use({ baseURL: servers.open })

// The list is the server's own route, answered here with a row in every state, so they can be seen side by side, in
// every design and both schemes
const looks = (['kufic', 'plain'] as const).flatMap((design) => (['light', 'dark'] as const).map((theme) => [design, theme] as const))
for (const [design, theme] of looks) {
  test(`a row in every state, in ${design}, ${theme}`, async ({ page }) => {
    await page.emulateMedia({ colorScheme: theme })
    await showIn(page, design)
    const jobs = galleryJobs()
    await page.route('**/api/v1/jobs', (route) => route.fulfill({ json: jobs }))
    await page.goto('/transfers')

    const rows = page.locator('[data-job]')
    await expect(rows).toHaveCount(jobs.length)
    const row = (id: string) => page.locator(`[data-job="${id}"]`)
    await expect(row('g1')).toContainText('releases.ubuntu.com · 1.2 GB of 5.8 GB · 12.4 MB/s · 6 min 10 s left')
    await expect(row('g1').getByRole('progressbar')).toHaveAttribute('aria-valuenow', '20')
    await expect(row('g1')).toContainText('20%')
    await expect(row('g3').getByRole('progressbar')).not.toHaveAttribute('aria-valuenow')
    await expect(row('g4')).toContainText('Queued · 820 MB')
    await expect(row('g4').getByRole('progressbar')).toHaveCount(0)
    await expect(row('g4')).toContainText('—')
    // One asked to come back later says when it's tried again, and why it waits
    await expect(row('g10')).toContainText('Waiting')
    await expect(row('g10')).toContainText("files.example.net · Retries in 25 minutes · This host's limit is reached.")
    await expect(row('g10').getByRole('progressbar')).toHaveCount(0)
    await expect(row('g5')).toContainText('Needs your answer')
    await expect(row('g6')).toContainText('Paused at 42%')
    await expect(row('g7')).toContainText('2 MB · completed 3 minutes ago · location://downloads/')
    await expect(row('g7').getByRole('progressbar')).toHaveCount(0)
    await expect(row('g8')).toContainText('The server refused the request (403)')
    await expect(row('g9')).toContainText('…')
    await expect(page.getByTestId('activity')).toContainText('5 running · 46.8 MB/s')
    await expect(page).toHaveTitle(/^\(5\) Naqel – \d+%$/)
    await expect(page.getByTestId('states').getByRole('tab', { name: /Failed\s*1/ })).toBeVisible()

    await settled(page)
    await expect(page.locator('html')).toHaveAttribute('data-design', design)
    await page.screenshot({ path: `${screenshots}/states-${design}-${theme}.png`, fullPage: true })
  })
}

// The same rows in Arabic, right to left, where a link or a path in a line keeps its own direction (NFR-USA-08)
for (const design of ['kufic', 'plain'] as const) {
  test(`a row in every state, in Arabic, in ${design}`, async ({ browser }) => {
    const page = await browser.newPage({ locale: 'ar', baseURL: servers.open })
    await showIn(page, design)
    const jobs = galleryJobs()
    await page.route('**/api/v1/jobs', (route) => route.fulfill({ json: jobs }))
    await page.goto('/transfers')

    await expect(page.locator('[data-job]')).toHaveCount(jobs.length)
    await expect(page.locator('html')).toHaveAttribute('dir', 'rtl')
    const row = (id: string) => page.locator(`[data-job="${id}"]`)
    await expect(row('g4')).toContainText('في قائمة الانتظار')
    await expect(row('g6')).toContainText('متوقف مؤقتًا')
    await expect(row('g10')).toContainText('خلال 25 دقيقة')
    // Kept whole between FSI and PDI, so it reads location://downloads/ and not /location://downloads
    expect(await row('g7').locator('bdi').textContent()).toBe('location://downloads/')
    await expect(page.getByTestId('activity')).toContainText('قيد التشغيل')
    await expect(page).toHaveTitle(/ناقل/)

    await settled(page)
    await page.screenshot({ path: `${screenshots}/states-${design}-arabic.png`, fullPage: true })
    await page.close()
  })
}

// And in German, whose words are long: a row's state, its line and the toolbar still fit
for (const design of ['kufic', 'plain'] as const) {
  test(`a row in every state, in German, in ${design}`, async ({ browser }) => {
    const page = await browser.newPage({ locale: 'de-DE', baseURL: servers.open })
    await showIn(page, design)
    const jobs = galleryJobs()
    await page.route('**/api/v1/jobs', (route) => route.fulfill({ json: jobs }))
    await page.goto('/transfers')

    await expect(page.locator('[data-job]')).toHaveCount(jobs.length)
    await expect(page.locator('html')).toHaveAttribute('lang', 'de')
    const row = (id: string) => page.locator(`[data-job="${id}"]`)
    await expect(row('g1')).toContainText('1,2 GB von 5,8 GB · 12,4 MB/s · noch 6 Min. 10 Sek.')
    await expect(row('g4')).toContainText('In der Warteschlange · 820 MB')
    await expect(row('g5')).toContainText('Benötigt Aufmerksamkeit')
    await expect(row('g10')).toContainText('Erneuter Versuch in 25 Minuten')
    await expect(page.getByTestId('activity')).toContainText('5 laufen · 46,8 MB/s')
    expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(page.viewportSize()!.width)

    await settled(page)
    await page.screenshot({ path: `${screenshots}/states-${design}-german.png`, fullPage: true })
    await page.close()
  })
}
