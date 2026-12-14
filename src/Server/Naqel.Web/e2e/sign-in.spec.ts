import { expect, test } from '@playwright/test'
import { screenshots, servers, setAppearance, settled } from './servers'

test.use({ baseURL: servers.protected })

test('a server with a password asks for it, keeps where the user was going, and signs out', async ({ page }) => {
  await page.goto('/transfers?state=failed')

  await expect(page).toHaveURL(/\/sign-in\?next=(\/|%2F)transfers(\?|%3F)state(=|%3D)failed$/)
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

  await expect(page).toHaveURL(/\/transfers\?state=failed$/)
  await expect(page.getByTestId('states').getByRole('tab', { name: /Failed/ })).toHaveAttribute('aria-selected', 'true')
  await expect(page.getByTestId('no-password')).toHaveCount(0)
  await expect(page.getByTestId('status')).toHaveText('Connected')

  // Signed in, it stays so on a reload; signed out, it asks again
  await page.reload()
  await expect(page.getByTestId('states').getByRole('tab', { name: /Failed/ })).toHaveAttribute('aria-selected', 'true')
  await page.getByRole('button', { name: 'Sign out' }).click()
  await expect(page).toHaveURL(/\/sign-in/)
  await page.goto('/transfers')
  await expect(page).toHaveURL(/\/sign-in/)
})

// FR-WEB-15: the sign-in page shows the design, light or dark, and language Naqel's settings name, as the server
// tells anyone, not what a new browser starts in
test('the sign-in page is drawn and worded as the settings say', async ({ request, browser }) => {
  expect((await request.post('/api/v1/auth/sign-in', { data: { password: servers.password } })).status()).toBe(204)
  await setAppearance(request, { design: 'plain', scheme: 'Dark', language: 'de' })
  try {
    const fresh = await browser.newContext({ baseURL: servers.protected })
    const newcomer = await fresh.newPage()
    await newcomer.goto('/transfers')
    await expect(newcomer).toHaveURL(/\/sign-in/)
    const html = newcomer.locator('html')
    await expect(html).toHaveAttribute('data-design', 'plain')
    await expect(html).toHaveClass(/\bdark\b/)
    await expect(html).toHaveAttribute('lang', 'de')
    await expect(newcomer.getByRole('button', { name: 'Anmelden' })).toBeVisible()
    await fresh.close()
  } finally {
    await setAppearance(request, { design: 'kufic', scheme: 'System', language: null })
  }
})
