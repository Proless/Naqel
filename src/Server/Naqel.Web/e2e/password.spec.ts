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
