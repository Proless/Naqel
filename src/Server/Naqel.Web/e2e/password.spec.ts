import { expect, test } from '@playwright/test'
import { screenshots, servers, settled } from './servers'

test.use({ baseURL: servers.fresh })

test("the banner's Set password gives the server one, and the banner goes", async ({ page, browser }) => {
  await page.goto('/downloads/all')
  const banner = page.getByTestId('no-password')
  await expect(banner).toBeVisible()

  await banner.getByRole('button', { name: 'Set password' }).click()
  const dialog = page.getByRole('dialog', { name: 'Set a password' })
  await expect(dialog).toBeVisible()
  await settled(page)
  await page.screenshot({ path: `${screenshots}/set-password.png` })

  // It checks before it asks the server
  await dialog.getByLabel('Password', { exact: true }).fill('short')
  await dialog.getByLabel('Password again', { exact: true }).fill('other')
  await dialog.getByRole('button', { name: 'Set password' }).click()
  await expect(dialog.getByText('Use at least 8 characters.')).toBeVisible()
  await expect(dialog.getByText("The two passwords aren't the same.")).toBeVisible()

  await dialog.getByLabel('Password', { exact: true }).fill('a long password')
  await dialog.getByLabel('Password again', { exact: true }).fill('a long password')
  await dialog.getByRole('button', { name: 'Set password' }).click()

  await expect(dialog).toHaveCount(0)
  await expect(page.getByText('The server has a password now', { exact: true })).toBeVisible()
  await expect(banner).toHaveCount(0)
  // This browser stays signed in; another one is asked for it
  await page.reload()
  await expect(page.getByRole('heading', { name: 'All downloads', level: 1 })).toBeVisible()
  await expect(page.getByRole('button', { name: 'Sign out' })).toBeVisible()
  const other = await browser.newPage({ baseURL: servers.fresh })
  await other.goto('/downloads/all')
  await expect(other).toHaveURL(/\/sign-in/)
  await other.close()
})

// After the test above, on the same server: it has the password that test gave it
test('the password is changed and removed in Settings, and API keys are made and removed', async ({ page, browser }) => {
  await page.goto('/sign-in')
  await page.getByLabel('Password', { exact: true }).fill('a long password')
  await page.getByRole('button', { name: 'Sign in' }).click()
  await expect(page).not.toHaveURL(/sign-in/)
  await page.goto('/settings')
  await expect(page.getByTestId('password-state')).toContainText('The server has a password.')

  // Changing it needs the current one
  await page.getByRole('button', { name: 'Change password' }).click()
  const change = page.getByRole('dialog', { name: 'Change the password' })
  await change.getByLabel('Current password', { exact: true }).fill('not the password')
  await change.getByLabel('New password', { exact: true }).fill('another long password')
  await change.getByLabel('New password again', { exact: true }).fill('another long password')
  await change.getByRole('button', { name: 'Change password' }).click()
  await expect(change.getByText("That isn't the password the server has now.")).toBeVisible()
  await change.getByLabel('Current password', { exact: true }).fill('a long password')
  await change.getByRole('button', { name: 'Change password' }).click()
  await expect(change).toHaveCount(0)
  await expect(page.locator('[data-slot="title"]', { hasText: 'Password changed' })).toBeVisible()
  // This browser stays signed in; the old password doesn't sign in another
  await page.reload()
  await expect(page.getByRole('heading', { name: 'Settings', level: 1 })).toBeVisible()
  const other = await browser.newPage({ baseURL: servers.fresh })
  expect((await other.request.post('/api/v1/auth/sign-in', { data: { password: 'a long password' } })).status()).toBe(401)
  expect((await other.request.post('/api/v1/auth/sign-in', { data: { password: 'another long password' } })).status()).toBe(204)
  await other.close()

  // A key is shown once, works, and stops working when it's removed
  const keys = page.getByTestId('keys')
  await keys.getByRole('button', { name: 'New API key' }).click()
  const create = page.getByRole('dialog', { name: 'New API key' })
  await create.getByRole('button', { name: 'Make key' }).click()
  await expect(create.getByText('Say what uses it')).toBeVisible()
  await create.getByLabel('Name').fill('e2e script')
  await create.getByRole('button', { name: 'Make key' }).click()
  const made = page.getByRole('dialog', { name: 'Copy the key now' })
  const key = await made.getByLabel('The new key').inputValue()
  expect(key).toMatch(/^naqel_/)
  await settled(page)
  await page.screenshot({ path: `${screenshots}/new-api-key.png` })
  await made.getByRole('button', { name: 'Done' }).click()
  await expect(keys.locator('[data-key="e2e script"]')).toBeVisible()
  const app = await browser.newContext({ baseURL: servers.fresh })
  expect((await app.request.get('/api/v1/jobs', { headers: { authorization: `Bearer ${key}` } })).status()).toBe(200)
  await settled(page)
  await page.screenshot({ path: `${screenshots}/access.png`, fullPage: true })

  await keys.getByRole('button', { name: 'Remove e2e script' }).click()
  await page.getByRole('dialog', { name: 'Remove e2e script?' }).getByRole('button', { name: 'Remove key' }).click()
  await expect(keys.locator('[data-key="e2e script"]')).toHaveCount(0)
  expect((await app.request.get('/api/v1/jobs', { headers: { authorization: `Bearer ${key}` } })).status()).toBe(401)
  await app.close()

  // Removing the password needs it too, and brings the banner back
  await page.getByRole('button', { name: 'Remove password' }).click()
  const remove = page.getByRole('dialog', { name: 'Remove the password?' })
  await remove.getByLabel('Current password', { exact: true }).fill('another long password')
  await remove.getByRole('button', { name: 'Remove password' }).click()
  await expect(remove).toHaveCount(0)
  await expect(page.getByTestId('no-password')).toBeVisible()
  await expect(page.getByTestId('password-state')).toContainText('The server has no password.')
})
