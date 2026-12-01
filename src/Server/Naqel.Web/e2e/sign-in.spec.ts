import { expect, test } from '@playwright/test'
import { screenshots, servers, settled } from './servers'

test.use({ baseURL: servers.protected })

test('a server with a password asks for it, keeps where the user was going, and signs out', async ({ page }) => {
  await page.goto('/downloads/failed')

  await expect(page).toHaveURL(/\/sign-in\?next=(\/|%2F)downloads(\/|%2F)failed$/)
  await expect(page).toHaveTitle('Sign in – Naqel')
  await settled(page)
  await page.screenshot({ path: `${screenshots}/sign-in.png` })

  const password = page.getByLabel('Password', { exact: true })
  await password.fill('not the password')
  await page.getByRole('button', { name: 'Sign in' }).click()
  await expect(page.getByText("That isn't the server's password.")).toBeVisible()
  await expect(password).toHaveAttribute('aria-invalid', 'true')

  await password.fill(servers.password)
  await page.getByRole('button', { name: 'Sign in' }).click()

  await expect(page).toHaveURL(/\/downloads\/failed$/)
  await expect(page.getByRole('heading', { name: 'Failed', level: 1 })).toBeVisible()
  await expect(page.getByTestId('no-password')).toHaveCount(0)
  await expect(page.getByTestId('status')).toHaveText('Connected')

  // Signed in, it stays so on a reload; signed out, it asks again
  await page.reload()
  await expect(page.getByRole('heading', { name: 'Failed', level: 1 })).toBeVisible()
  await page.getByRole('button', { name: 'Sign out' }).click()
  await expect(page).toHaveURL(/\/sign-in/)
  await page.goto('/downloads/all')
  await expect(page).toHaveURL(/\/sign-in/)
})
