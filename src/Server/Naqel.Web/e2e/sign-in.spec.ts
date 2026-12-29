import { expect, test } from '@playwright/test'
import { screenshots, servers, settled } from './servers'

test.use({ baseURL: servers.protected })

test('a server with a password asks for it, keeps where the user was going, and signs out', async ({ page }) => {
  await page.goto('/locations/downloads/trash')

  await expect(page).toHaveURL(/\/sign-in\?next=(\/|%2F)locations(\/|%2F)downloads(\/|%2F)trash$/)
  await expect(page).toHaveTitle('Sign in – Naqel')
  await settled(page)
  await page.screenshot({ path: `${screenshots}/sign-in.png` })

  const password = page.getByLabel('Password', { exact: true })
  await password.fill('not the password')
  await page.getByRole('button', { name: 'Sign in' }).click()
  await expect(page.getByText('Incorrect password.')).toBeVisible()
  await expect(password).toHaveAttribute('aria-invalid', 'true')

  await password.fill(servers.password)
  await page.getByRole('button', { name: 'Sign in' }).click()

  await expect(page).toHaveURL(/\/locations\/downloads\/trash$/)
  await expect(page.getByText('The trash is empty')).toBeVisible()
  await expect(page.getByTestId('no-password')).toHaveCount(0)
  await expect(page.getByTestId('status')).toHaveText('Connected')

  // Signed in, it stays so on a reload; signed out, it asks again
  await page.reload()
  await expect(page.getByText('The trash is empty')).toBeVisible()
  await page.getByRole('button', { name: 'Sign out' }).click()
  await expect(page).toHaveURL(/\/sign-in/)
  await page.goto('/transfers')
  await expect(page).toHaveURL(/\/sign-in/)
})
