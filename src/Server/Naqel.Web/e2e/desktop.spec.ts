import { expect, test, type Page } from '@playwright/test'
import { servers } from './servers'

// The desktop app serves the same UI to its window, on an API with no password or API keys; its answer about access
// says so, served here by intercepting it
test.use({ baseURL: servers.open })

const desktop = (page: Page, allowed: boolean) =>
  page.route('**/api/v1/auth', (route) => route.fulfill({ json: { passwordSet: false, passwordFromConfiguration: false, allowed, desktop: true } }))

test("the desktop's window shows no password banner, password or API keys", async ({ page }) => {
  await desktop(page, true)
  await page.goto('/settings')
  await expect(page.getByRole('heading', { name: 'Settings', level: 1 })).toBeVisible()
  await expect(page.getByTestId('downloads')).toBeVisible()
  await expect(page.getByTestId('no-password')).toHaveCount(0)
  await expect(page.getByTestId('password')).toHaveCount(0)
  await expect(page.getByTestId('keys')).toHaveCount(0)
  await expect(page.getByRole('button', { name: 'Sign out' })).toHaveCount(0)
})

test("outside the desktop's window, its page says to open Naqel from the window, and asks for no password", async ({ page }) => {
  await desktop(page, false)
  await page.goto('/downloads/all')
  await expect(page).toHaveURL(/\/sign-in/)
  await expect(page.getByRole('heading', { name: 'Open Naqel from its window', level: 1 })).toBeVisible()
  await expect(page.getByLabel('Password', { exact: true })).toHaveCount(0)
})
