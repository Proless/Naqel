import { expect, test, type Page } from '@playwright/test'
import { newOf } from './new'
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
  const completed = page.getByTestId('group-completed')
  await expect(completed.locator(`[data-job="${job.id}"]`)).toBeVisible({ timeout: 15_000 })
  await expect(row).toContainText('e2e-in')
  await expect(row).toContainText('e2e-out')
  await expect(row).toContainText('2.1 MB')
  // One that's over has no progress bar
  await expect(row.getByRole('progressbar')).toHaveCount(0)
  await expect(page.getByText('hello.bin completed', { exact: true })).toBeVisible()
  await settled(page)
  await page.screenshot({ path: `${screenshots}/transfers-light.png` })

  // The toast's action shows its group by itself, with the others beside it
  await page.getByRole('button', { name: 'Show' }).click()
  await expect(page).toHaveURL(/\/transfers\?group=completed$/)
  const groups = page.getByTestId('groups')
  await expect(groups.getByRole('link', { name: 'Completed 1' })).toHaveAttribute('aria-current', 'page')
  await expect(row).toBeVisible()
  await groups.getByRole('link', { name: /^In progress/ }).click()
  await expect(page.getByText('No transfers in progress')).toBeVisible()
  await expect(row).toHaveCount(0)

  // Removed elsewhere, it goes here too
  await groups.getByRole('link', { name: 'Overview' }).click()
  await expect(row).toBeVisible()
  expect((await request.delete(`/api/v1/jobs/${job.id}`)).ok()).toBeTruthy()
  await expect(page.locator(`[data-job="${job.id}"]`)).toHaveCount(0)
})

test('without any transfers the page says what each type is, and starts one in its place', async ({ page }) => {
  await page.route('**/api/v1/jobs', (route) => (route.request().method() === 'GET' ? route.fulfill({ json: [] }) : route.continue()))
  // There's no group to look at, and nothing to filter
  await page.goto('/transfers?group=queue&type=upload')
  await expect(page).toHaveURL(/\/transfers$/)
  const first = page.getByTestId('first-run')
  await expect(first.getByRole('heading', { name: 'No transfers yet' })).toBeVisible()
  await expect(first.getByRole('listitem')).toHaveText([/^Download.*web address.*A location/, /^Upload.*Files on your device or in a location.*A location or a link/, /^Copy.*Files in a location.*Another location/, /^Move.*Files in a location.*Another location/])
  await expect(page.getByRole('heading', { name: 'Transfers', level: 1 })).toHaveCount(1)
  await expect(page.getByTestId('groups')).toHaveCount(0)
  await settled(page)
  await page.screenshot({ path: `${screenshots}/first-run.png` })

  // What it's from opens New in its place, and closing New brings it back
  await first.getByLabel('From', { exact: true }).fill('https://example.com/file.zip')
  await first.getByLabel('From', { exact: true }).press('Enter')
  await expect(newOf(page)).toBeVisible()
  await expect(first).toHaveCount(0)
  await newOf(page).getByRole('button', { name: 'Close' }).click()
  await expect(first.getByRole('button', { name: 'New transfer' })).toBeFocused()

  // A phone has its own button for a new transfer, so it's there once
  await page.setViewportSize({ width: 375, height: 760 })
  await expect(first.getByLabel('From', { exact: true })).toHaveCount(0)
  await expect(page.getByRole('button', { name: 'New transfer' })).toHaveCount(1)
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(375)
  await settled(page)
  await page.screenshot({ path: `${screenshots}/first-run-phone.png` })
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
  await expect(page.getByText('No transfers yet')).toBeVisible()
  // Nothing scrolls sideways
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(375)
})
