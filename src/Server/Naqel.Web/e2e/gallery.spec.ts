import { expect, test } from '@playwright/test'
import { galleryJobs } from './jobs'
import { screenshots, servers, settled } from './servers'

test.use({ baseURL: servers.open })

// The list is the server's own route, answered here with a row in every state, so they can be seen side by side
for (const theme of ['light', 'dark'] as const) {
  test(`a row in every state, in ${theme}`, async ({ page }) => {
    await page.emulateMedia({ colorScheme: theme })
    await page.route('**/api/v1/jobs', (route) => route.fulfill({ json: galleryJobs }))
    await page.goto('/downloads/all')

    const rows = page.locator('[data-job]')
    await expect(rows).toHaveCount(galleryJobs.length)
    const row = (id: string) => page.locator(`[data-job="${id}"]`)
    await expect(row('g1')).toContainText('releases.ubuntu.com · 1.2 GB of 5.8 GB · 12.4 MB/s · 6 min 10 s left')
    await expect(row('g1').getByRole('progressbar')).toHaveAttribute('aria-valuenow', '20')
    await expect(row('g1')).toContainText('20%')
    await expect(row('g3').getByRole('progressbar')).not.toHaveAttribute('aria-valuenow')
    await expect(row('g4')).toContainText('Waiting in the queue · 820 MB')
    await expect(row('g4').getByRole('progressbar')).toHaveCount(0)
    await expect(row('g4')).toContainText('—')
    await expect(row('g5')).toContainText('Waiting for an answer to a question')
    await expect(row('g6')).toContainText('Paused at 42%')
    await expect(row('g7')).toContainText('2 MB · finished 3 minutes ago · location://downloads/')
    await expect(row('g7').getByRole('progressbar')).toHaveCount(0)
    await expect(row('g8')).toContainText('The server refused the request (403)')
    await expect(row('g9')).toContainText('…')
    await expect(page.getByTestId('activity')).toContainText('5 running · 46.8 MB/s')
    await expect(page).toHaveTitle(/^\(5\) Naqel – \d+%$/)
    const counts = page.getByRole('navigation', { name: 'Sections' })
    await expect(counts.getByRole('link', { name: /Failed\s*1/ })).toBeVisible()

    await settled(page)
    await page.screenshot({ path: `${screenshots}/states-${theme}.png`, fullPage: true })
  })
}
