import { expect, test, type Page } from '@playwright/test'
import { itemIn, itemsIn, pasteLinks } from './new'
import { screenshots, servers, settled } from './servers'

// Signing in to a website: what it asks and refuses needs no internet. What a link that wants a sign-in says does, so that's
// answered here
test.use({ baseURL: servers.open })

const link = 'https://www.youtube.com/watch?v=jNQXAC9IVRw'
const why = '[youtube] jNQXAC9IVRw: Sign in to confirm you’re not a bot. This helps protect our community.'
const cookies = (domain: string) => `# Netscape HTTP Cookie File\n.${domain}\tTRUE\t/\tTRUE\t0\tSID\tabc123\n`
const prompt = (page: Page) => page.getByRole('dialog', { name: 'Sign in to a website' })
const toast = (page: Page, text: string) => page.locator('[data-slot="title"]', { hasText: text })

test.afterEach(async ({ request }) => {
  const accounts = (await (await request.get('/api/v1/accounts')).json()) as { service: string; id: string }[]
  for (const account of accounts) await request.delete(`/api/v1/accounts/${account.service}/${account.id}`)
})

test('a site is signed in to with its cookies or a password on the accounts page, which says what is wrong with them', async ({ page }) => {
  await page.goto('/settings/accounts')
  await page.getByRole('button', { name: 'Sign in to Websites' }).click()
  const dialog = prompt(page)
  await expect(dialog.getByRole('link', { name: 'How to get cookies' })).toHaveAttribute('target', '_blank')

  // Another site's cookies are refused
  await dialog.getByLabel('Site').fill('vimeo.com')
  await dialog.getByLabel('Cookies', { exact: true }).fill(cookies('youtube.com'))
  await settled(page)
  await page.screenshot({ path: `${screenshots}/site-sign-in.png` })
  await dialog.getByRole('button', { name: 'Sign in', exact: true }).click()
  await expect(dialog).toContainText('No cookies for vimeo.com found')
  await expect(dialog.getByLabel('Cookies', { exact: true })).toHaveValue('')
  await settled(page)
  await page.screenshot({ path: `${screenshots}/site-sign-in-refused.png` })

  await dialog.getByRole('combobox', { name: 'Sign in with' }).click()
  // No browser is on this computer
  await expect(page.getByRole('option')).toHaveText(['Cookies', 'User name and password'])
  await page.getByRole('option', { name: 'User name and password' }).click()
  await expect(dialog.getByLabel('Cookies', { exact: true })).toHaveCount(0)
  await dialog.getByLabel('User name').fill('jane@example.test')
  await dialog.getByLabel('Password', { exact: true }).fill('secret')
  await settled(page)
  await page.screenshot({ path: `${screenshots}/site-sign-in-password.png` })
  await dialog.getByRole('button', { name: 'Sign in', exact: true }).click()

  await expect(toast(page, 'Signed in to vimeo.com')).toBeVisible()
  const account = page.getByTestId('accounts').locator('[data-account="websites/vimeo.com"]')
  await expect(account).toContainText('jane@example.test')
  await expect(account).toContainText('vimeo.com')
  await expect(account).toContainText('Websites')
  await settled(page)
  await page.screenshot({ path: `${screenshots}/site-accounts.png` })
})

test('a link that needs an account is signed in to from its row in New, and then looked at again', async ({ page }) => {
  let signedIn = false
  await page.route('**/api/v1/transfers/inspect', (route) =>
    signedIn
      ? route.fulfill({ json: { resolver: 'ytdlp', view: { title: 'Me at the zoo', facts: [], blocks: [], refreshOn: [] } } })
      : route.fulfill({ status: 422, contentType: 'application/problem+json', json: { code: 'SignInNeeded', detail: `${why} Sign in to the site under Accounts, then retry.`, service: 'websites' } }),
  )
  await page.goto('/transfers')
  await pasteLinks(page, link)
  const card = itemIn(page)
  await expect(card).toContainText('Sign in to confirm you’re not a bot')
  await settled(page)
  await page.screenshot({ path: `${screenshots}/new-needs-sign-in.png` })

  await card.getByRole('button', { name: 'Sign in' }).click()
  // Its prompt opens over New, about the link's site
  await expect(prompt(page).getByLabel('Site')).toHaveValue('youtube.com')
  signedIn = true
  await prompt(page).getByLabel('Cookies', { exact: true }).fill(cookies('youtube.com'))
  await prompt(page).getByRole('button', { name: 'Sign in', exact: true }).click()

  await expect(prompt(page)).toHaveCount(0)
  await expect(toast(page, 'Signed in to youtube.com')).toBeVisible()
  await expect(card).toContainText('Me at the zoo')
  await expect(card.getByRole('button', { name: 'Sign in' })).toHaveCount(0)
  await expect.poll(itemsIn(page)).toEqual([link])
})
