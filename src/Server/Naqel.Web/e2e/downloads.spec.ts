import { expect, test, type Page } from '@playwright/test'
import { screenshots, servers, settled } from './servers'

test.use({ baseURL: servers.open })

const sidebar = (page: Page) => page.getByRole('navigation', { name: 'Sections' })

test('downloads show, change and go as they happen, with a toast when one finishes', async ({ page, request }) => {
  await page.goto('/')

  await expect(page).toHaveURL(/\/downloads\/all$/)
  await expect(page.getByTestId('no-password')).toBeVisible()
  await expect(page.getByTestId('status')).toHaveText('Connected')
  await expect(page.getByText('No downloads yet')).toBeVisible()
  await expect(page).toHaveTitle('All downloads – Naqel')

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
  await expect(row.getByText('Completed')).toBeVisible({ timeout: 15_000 })
  await expect(row).toContainText('2.1 MB')
  await expect(row).toContainText('Done')
  // A finished download has no progress bar
  await expect(row.getByRole('progressbar')).toHaveCount(0)
  await expect(page.getByText('hello.bin finished', { exact: true })).toBeVisible()
  await expect(page.getByText('1 item · 2.1 MB total')).toBeVisible()
  await settled(page)
  await page.screenshot({ path: `${screenshots}/downloads-light.png` })

  // The side bar counts them, and the toast's action shows them
  await expect(sidebar(page).getByRole('link', { name: /Completed\s*1/ })).toBeVisible()
  await page.getByRole('button', { name: 'Show' }).click()
  await expect(page).toHaveURL(/\/downloads\/completed$/)
  await expect(page.locator(`[data-job="${job.id}"]`)).toBeVisible()
  await sidebar(page).getByRole('link', { name: /Active/ }).click()
  await expect(page.getByText('Nothing is downloading')).toBeVisible()

  // Removed elsewhere, it goes here too
  await sidebar(page).getByRole('link', { name: /All/ }).click()
  expect((await request.delete(`/api/v1/jobs/${job.id}`)).ok()).toBeTruthy()
  await expect(page.locator(`[data-job="${job.id}"]`)).toHaveCount(0)
})

test('the theme follows the system until the user picks one, which stays', async ({ page }) => {
  await page.emulateMedia({ colorScheme: 'light' })
  await page.goto('/downloads/all')
  await expect(page.locator('html')).toHaveAttribute('data-theme', 'light')

  await page.getByRole('button', { name: 'Switch to dark mode' }).click()

  await expect(page.locator('html')).toHaveAttribute('data-theme', 'dark')
  await page.reload()
  await expect(page.locator('html')).toHaveAttribute('data-theme', 'dark')
  await expect(page.getByText('No downloads yet')).toBeVisible()
  await settled(page)
  await page.screenshot({ path: `${screenshots}/downloads-dark.png` })
  await page.getByRole('button', { name: 'Switch to light mode' }).click()
  await expect(page.locator('html')).toHaveAttribute('data-theme', 'light')
})

test('on a phone the side bar is a drawer', async ({ page }) => {
  await page.setViewportSize({ width: 375, height: 760 })
  await page.goto('/downloads/all')

  await expect(sidebar(page)).toHaveCount(0)
  await settled(page)
  await page.screenshot({ path: `${screenshots}/phone.png` })
  await page.getByRole('button', { name: 'Open the menu' }).click()
  await expect(sidebar(page)).toBeVisible()
  await settled(page)
  await page.screenshot({ path: `${screenshots}/phone-drawer.png` })
  await sidebar(page).getByRole('link', { name: /Failed/ }).click()

  await expect(page).toHaveURL(/\/downloads\/failed$/)
  await expect(sidebar(page)).toHaveCount(0)
  await expect(page.getByText('Nothing has failed')).toBeVisible()
  // Nothing scrolls sideways
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(375)
})

test('a section that comes later says so', async ({ page }) => {
  await page.goto('/plugins')

  await expect(page.getByRole('heading', { name: 'Plugins', level: 1 })).toBeVisible()
  await expect(page.getByText(/come to the web UI next/)).toBeVisible()
  await expect(page).toHaveTitle('Plugins – Naqel')
})
