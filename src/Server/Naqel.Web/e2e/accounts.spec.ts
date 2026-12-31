import { expect, test } from '@playwright/test'
import { screenshots, servers, settled } from './servers'

// The accounts of a service, such as Real-Debrid, can't be signed in to without the internet, so the accounts, the services
// and a sign-in's prompt are served by intercepting the API, and what the page sends is checked
test.use({ baseURL: servers.open })

test('accounts are listed, signed in to and signed out of, and a sign-in\'s prompt opens on their page', async ({ page }) => {
  await page.route('**/api/v1/accounts', (route) =>
    route.fulfill({ json: [{ service: 'cloud', id: 'u-1', name: 'sam@example.test' }] }),
  )
  await page.route('**/api/v1/accounts/services', (route) =>
    route.fulfill({ json: [{ service: 'cloud', title: 'Example Cloud', pluginId: null }, { service: 'video', title: 'Example Video', pluginId: null }] }),
  )
  await page.route('**/api/v1/accounts/video', (route) => route.fulfill({ json: { service: 'video', id: 'v-9', name: 'Sam' } }))
  const signedOut: string[] = []
  await page.route('**/api/v1/accounts/cloud/*', async (route) => {
    signedOut.push(`${route.request().method()} ${new URL(route.request().url()).pathname}`)
    await route.fulfill({ status: 204 })
  })
  let waiting: unknown[] = []
  await page.route('**/api/v1/prompts', (route) => route.fulfill({ json: waiting }))
  const responses: unknown[] = []
  await page.route('**/api/v1/prompts/*/response', async (route) => {
    responses.push(route.request().postDataJSON())
    await route.fulfill({ status: 204 })
  })

  await page.goto('/settings/accounts')
  const account = page.getByTestId('accounts').locator('[data-account="cloud/u-1"]')
  await expect(account).toContainText('sam@example.test')
  await expect(account).toContainText('Example Cloud')
  await expect(page.getByTestId('services').locator('[data-service="cloud"]')).toContainText('1 account signed in')
  await expect(page.getByTestId('services').locator('[data-service="video"]')).toContainText('Not signed in')
  await settled(page)
  await page.screenshot({ path: `${screenshots}/accounts.png`, fullPage: true })

  const signIn = page.getByRole('button', { name: 'Sign in to Example Video' })
  await signIn.press('Enter')
  await expect(page.locator('[data-slot="title"]', { hasText: 'Signed in to Example Video as Sam' })).toBeVisible()
  // It was off meanwhile, which takes the focus from a button
  await expect(signIn).toBeFocused()

  await account.getByRole('button', { name: 'Sign out of sam@example.test' }).click()
  const confirm = page.getByRole('dialog', { name: 'Sign out of sam@example.test?' })
  await confirm.getByRole('button', { name: 'Sign out' }).click()
  await expect(confirm).toHaveCount(0)
  expect(signedOut).toEqual(['DELETE /api/v1/accounts/cloud/u-1'])

  // One cut off by a proxy, with no prompt waiting for it, failed
  await page.route('**/api/v1/accounts/video', (route) => route.fulfill({ status: 504, body: '<html>' }))
  await signIn.click()
  await expect(page.locator('[data-slot="title"]', { hasText: "Couldn't sign in to Example Video" })).toBeVisible()

  // A sign-in's prompt, which belongs to no download, opens on this page too
  waiting = [
    {
      id: 'q-sign-in',
      asked: new Date().toISOString(),
      pluginId: null,
      request: {
        key: 'prompts.example',
        title: 'Sign in to Example Video',
        arguments: {},
        transferId: null,
        view: {
          title: null,
          image: '',
          imageType: null,
          facts: [],
          refreshOn: [],
          blocks: [
            { type: 'text', text: 'Open the page, sign in, and paste the code it shows.', key: null, arguments: {} },
            {
              type: 'fields',
              fields: [{ key: 'code', title: 'Code from the page', kind: 'Text', description: null, default: null, choices: [], choiceTitles: {}, choiceFacts: {}, multiple: false, visibleWhen: null, required: true, multiline: false, group: null }],
            },
            {
              type: 'actions',
              actions: [
                { key: 'page', title: 'Open the sign-in page', kind: 'Secondary', url: 'https://video.example.test/device' },
                { key: 'signIn', title: 'Sign in', kind: 'Primary', url: null },
              ],
            },
          ],
        },
      },
    },
  ]
  await page.reload()
  const dialog = page.getByRole('dialog', { name: 'Sign in to Example Video' })
  await expect(dialog).toBeVisible()
  // Put aside, it opens again with the button that signs in, which has the focus again when it's put aside once more
  await dialog.getByRole('button', { name: 'Later' }).click()
  await expect(dialog).toHaveCount(0)
  await signIn.press('Enter')
  await expect(dialog).toBeVisible()
  await page.keyboard.press('Escape')
  await expect(dialog).toHaveCount(0)
  await expect(signIn).toBeFocused()
  await signIn.press('Enter')
  // A button with a web page opens it in a tab of its own, and is no response
  const signInPage = dialog.getByRole('link', { name: 'Open the sign-in page' })
  await expect(signInPage).toHaveAttribute('href', 'https://video.example.test/device')
  await expect(signInPage).toHaveAttribute('target', '_blank')
  await dialog.getByLabel('Code from the page').fill('ABCD-1234')
  await settled(page)
  await page.screenshot({ path: `${screenshots}/prompt-sign-in.png` })
  await dialog.getByRole('button', { name: 'Sign in', exact: true }).click()
  await expect(dialog).toHaveCount(0)
  expect(responses).toEqual([{ action: 'signIn', values: { code: 'ABCD-1234' } }])
})
