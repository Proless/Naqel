import { expect, test, type Page } from '@playwright/test'
import { screenshots, servers, setAppearance, settled } from './servers'

test.use({ baseURL: servers.open })

const sections = (page: Page) => page.getByRole('navigation', { name: 'Sections' })

test('downloads show, change and go as they happen, with a toast when one finishes', async ({ page, request }) => {
  await page.goto('/')

  await expect(page).toHaveURL(/\/transfers$/)
  await expect(page.getByTestId('no-password')).toBeVisible()
  await expect(page.getByTestId('status')).toHaveText('Connected')
  await expect(page.getByText('No transfers yet')).toBeVisible()
  await expect(page).toHaveTitle('Transfers – Naqel')

  // A job added elsewhere, through the API, shows up without reloading and follows its job to the end
  for (const [name, path] of [['e2e-in', servers.input], ['e2e-out', servers.output]]) {
    const added = await request.post('/api/v1/locations', { data: { name, kind: 'folder', settings: { path } } })
    expect(added.ok()).toBeTruthy()
  }
  const added = await request.post('/api/v1/jobs', {
    data: { reference: 'location://e2e-in/hello.bin', destination: 'location://e2e-out/', labels: ['e2e'] },
  })
  expect(added.status()).toBe(201)
  const job = (await added.json()) as { id: string }

  const row = page.locator(`[data-job="${job.id}"]`)
  await expect(row).toBeVisible()
  await expect(row.getByText('hello.bin')).toBeVisible()
  await expect(row.getByText('Completed', { exact: true })).toBeVisible({ timeout: 15_000 })
  await expect(row).toContainText('2.1 MB')
  await expect(row).toContainText('100%')
  // A completed download has no progress bar
  await expect(row.getByRole('progressbar')).toHaveCount(0)
  await expect(page.getByText('hello.bin completed', { exact: true })).toBeVisible()
  await expect(page.getByText('1 transfer · 2.1 MB total')).toBeVisible()
  await settled(page)
  await page.screenshot({ path: `${screenshots}/transfers-light.png` })

  // The page's tabs count them, and the toast's action shows them
  const states = page.getByTestId('states')
  await expect(states.getByRole('tab', { name: /Completed\s*1/ })).toBeVisible()
  await page.getByRole('button', { name: 'Show' }).click()
  await expect(page).toHaveURL(/\/transfers\?state=completed$/)
  await expect(states.getByRole('tab', { name: /Completed/ })).toHaveAttribute('aria-selected', 'true')
  await expect(page.locator(`[data-job="${job.id}"]`)).toBeVisible()
  await states.getByRole('tab', { name: /Active/ }).click()
  await expect(page.getByText('No active transfers')).toBeVisible()

  // Removed elsewhere, it goes here too
  await states.getByRole('tab', { name: /All/ }).click()
  expect((await request.delete(`/api/v1/jobs/${job.id}`)).ok()).toBeTruthy()
  await expect(page.locator(`[data-job="${job.id}"]`)).toHaveCount(0)
})

test("light or dark follows the system until it's switched, which every browser then shows", async ({ page, browser, request }) => {
  try {
    await page.emulateMedia({ colorScheme: 'light' })
    await page.goto('/transfers')
    const html = page.locator('html')
    await expect(html).not.toHaveClass(/\bdark\b/)

    await page.getByRole('button', { name: 'Switch to dark mode' }).click()

    await expect(html).toHaveClass(/\bdark\b/)
    await page.reload()
    await expect(html).toHaveClass(/\bdark\b/)
    // It's one of Naqel's settings, not this browser's: another, on a light system, shows it dark too
    const other = await browser.newPage({ colorScheme: 'light', baseURL: servers.open })
    await other.goto('/transfers')
    await expect(other.locator('html')).toHaveClass(/\bdark\b/)
    await other.close()
    await expect(page.getByText('No transfers yet')).toBeVisible()
    await settled(page)
    await page.screenshot({ path: `${screenshots}/transfers-dark.png` })
    await page.getByRole('button', { name: 'Switch to light mode' }).click()
    await expect(html).not.toHaveClass(/\bdark\b/)
  } finally {
    await setAppearance(request, { scheme: 'System' })
  }
})

test('on a phone the sections are a bar at the bottom', async ({ page }) => {
  await page.setViewportSize({ width: 375, height: 760 })
  await page.goto('/locations')

  const bar = sections(page)
  await expect(bar.getByRole('link')).toHaveText(['Transfers', 'Search videos', 'Locations', 'Settings'])
  await expect(bar.getByRole('link', { name: 'Locations' })).toHaveAttribute('aria-current', 'page')
  const box = (await bar.boundingBox())!
  expect(Math.round(box.y + box.height)).toBe(760)
  await settled(page)
  await page.screenshot({ path: `${screenshots}/phone.png` })
  await bar.getByRole('link', { name: 'Transfers' }).click()
  await page.getByTestId('states').getByRole('tab', { name: /Failed/ }).click()

  await expect(page).toHaveURL(/\/transfers\?state=failed$/)
  await expect(page.getByText('No failed transfers')).toBeVisible()
  // Nothing scrolls sideways
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(375)
})
