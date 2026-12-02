import { expect, test } from '@playwright/test'
import { screenshots, servers, settled } from './servers'

// No plugin in the image signs in to a service, so the accounts, the services and a sign-in's question are served by
// intercepting the API, and what the page sends is checked
test.use({ baseURL: servers.open })

test('accounts are listed, signed in to and signed out of, and a sign-in\'s question opens on their page', async ({ page }) => {
  await page.route('**/api/v1/accounts', (route) =>
    route.fulfill({ json: [{ service: 'cloud', id: 'u-1', name: 'sam@example.test' }] }),
  )
  await page.route('**/api/v1/accounts/services', (route) =>
    route.fulfill({ json: [{ service: 'cloud', title: 'Example Cloud' }, { service: 'video', title: 'Example Video' }] }),
  )
  await page.route('**/api/v1/accounts/video', (route) => route.fulfill({ json: { service: 'video', id: 'v-9', name: 'Sam' } }))
  const signedOut: string[] = []
  await page.route('**/api/v1/accounts/cloud/*', async (route) => {
    signedOut.push(`${route.request().method()} ${new URL(route.request().url()).pathname}`)
    await route.fulfill({ status: 204 })
  })
  let waiting: unknown[] = []
  await page.route('**/api/v1/interactions', (route) => route.fulfill({ json: waiting }))
  const answers: unknown[] = []
  await page.route('**/api/v1/interactions/*/answer', async (route) => {
    answers.push(route.request().postDataJSON())
    await route.fulfill({ status: 204 })
  })

  await page.goto('/accounts')
  const account = page.getByTestId('accounts').locator('[data-account="cloud/u-1"]')
  await expect(account).toContainText('sam@example.test')
  await expect(account).toContainText('Example Cloud')
  await expect(page.getByTestId('services').locator('[data-service="cloud"]')).toContainText('1 account signed in')
  await expect(page.getByTestId('services').locator('[data-service="video"]')).toContainText('Not signed in')
  await settled(page)
  await page.screenshot({ path: `${screenshots}/accounts.png`, fullPage: true })

  await page.getByRole('button', { name: 'Sign in to Example Video' }).click()
  await expect(page.locator('[data-slot="title"]', { hasText: 'Signed in to Example Video as Sam' })).toBeVisible()

  await account.getByRole('button', { name: 'Sign out of sam@example.test' }).click()
  const confirm = page.getByRole('dialog', { name: 'Sign out of sam@example.test?' })
  await confirm.getByRole('button', { name: 'Sign out' }).click()
  await expect(confirm).toHaveCount(0)
  expect(signedOut).toEqual(['DELETE /api/v1/accounts/cloud/u-1'])

  // A sign-in's question, which belongs to no download, opens on this page too
  waiting = [
    {
      id: 'q-sign-in',
      asked: new Date().toISOString(),
      request: { kind: 'OpenUrl', title: 'Sign in to Example Video', message: 'Open the page, sign in, and paste the code it shows.', choices: [], url: 'https://video.example.test/device', image: '', imageType: null, jobId: null },
    },
  ]
  await page.reload()
  const dialog = page.getByRole('dialog', { name: 'Sign in to Example Video' })
  await expect(dialog).toBeVisible()
  await dialog.getByLabel(/paste what the page gave you/).fill('ABCD-1234')
  await dialog.getByRole('button', { name: 'Answer' }).click()
  await expect(dialog).toHaveCount(0)
  expect(answers).toEqual([{ value: 'ABCD-1234' }])
})
