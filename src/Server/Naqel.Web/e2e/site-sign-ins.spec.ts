import { expect, test, type Page } from '@playwright/test'
import { job } from './jobs'
import { screenshots, servers, settled } from './servers'

// Signing in to a site for yt-dlp, with the plugin's own question from the image: what it asks and refuses needs no
// internet. What yt-dlp says of a link does, so that's answered here, as are the transfers
test.use({ baseURL: servers.open })

const link = 'https://www.youtube.com/watch?v=jNQXAC9IVRw'
const why = '[youtube] jNQXAC9IVRw: Sign in to confirm you’re not a bot. This helps protect our community.'
const cookies = (domain: string) => `# Netscape HTTP Cookie File\n.${domain}\tTRUE\t/\tTRUE\t0\tSID\tabc123\n`
const question = (page: Page) => page.getByRole('dialog', { name: 'Sign in to a video site' })
const toast = (page: Page, text: string) => page.locator('[data-slot="title"]', { hasText: text })

test.afterEach(async ({ request }) => {
  const accounts = (await (await request.get('/api/v1/accounts')).json()) as { service: string; id: string }[]
  for (const account of accounts) await request.delete(`/api/v1/accounts/${account.service}/${account.id}`)
})

test('a site is signed in to with its cookies or a password on the accounts page, which says what is wrong with them', async ({ page }) => {
  await page.goto('/accounts')
  await page.getByRole('button', { name: 'Sign in to Video sites (yt-dlp)' }).click()
  const dialog = question(page)
  await expect(dialog.getByRole('link', { name: 'How to get cookies' })).toHaveAttribute('target', '_blank')

  // Another site's cookies are refused, and a site that takes no password
  await dialog.getByLabel('Site').fill('vimeo.com')
  await dialog.getByLabel('Cookies', { exact: true }).fill(cookies('youtube.com'))
  await settled(page)
  await page.screenshot({ path: `${screenshots}/site-sign-in.png` })
  await dialog.getByRole('button', { name: 'Sign in', exact: true }).click()
  await expect(dialog).toContainText('None of these cookies are for vimeo.com')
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

  await expect(toast(page, 'Signed in to Video sites (yt-dlp) as jane@example.test')).toBeVisible()
  const account = page.getByTestId('accounts').locator('[data-account="ytdlp/vimeo.com"]')
  await expect(account).toContainText('jane@example.test')
  await expect(account).toContainText('vimeo.com')
  await expect(account).toContainText('Video sites (yt-dlp)')
  await settled(page)
  await page.screenshot({ path: `${screenshots}/site-accounts.png` })
})

test('a link that needs an account is signed in to from its card in New, and then looked at again', async ({ page }) => {
  let signedIn = false
  await page.route('**/api/v1/jobs/inspect', (route) =>
    signedIn
      ? route.fulfill({ json: { resolver: 'ytdlp', view: { title: 'Me at the zoo', facts: [], blocks: [], refreshOn: [] } } })
      : route.fulfill({ status: 422, contentType: 'application/problem+json', json: { code: 'SignInNeeded', detail: `${why} Sign in to the site under Accounts, then retry.`, service: 'ytdlp' } }),
  )
  await page.goto('/transfers')
  await page.getByRole('button', { name: /^New\b/ }).click()
  const dialog = page.getByRole('dialog', { name: 'New transfer' })
  await dialog.getByLabel('Links').fill(link)
  const card = dialog.locator('[data-link]')
  await expect(card).toContainText('Sign in to confirm you’re not a bot')
  await settled(page)
  await page.screenshot({ path: `${screenshots}/new-needs-sign-in.png` })

  await card.getByRole('button', { name: 'Sign in' }).click()
  // Its question opens over New, about the link's site
  await expect(question(page).getByLabel('Site')).toHaveValue('youtube.com')
  signedIn = true
  await question(page).getByLabel('Cookies', { exact: true }).fill(cookies('youtube.com'))
  await question(page).getByRole('button', { name: 'Sign in', exact: true }).click()

  await expect(question(page)).toHaveCount(0)
  await expect(toast(page, 'Signed in to Video sites (yt-dlp) as youtube.com')).toBeVisible()
  await expect(card).toContainText('Me at the zoo')
  await expect(card.getByRole('button', { name: 'Sign in' })).toHaveCount(0)
  await expect(dialog.getByLabel('Links')).toHaveValue(link)
})

test('a transfer that failed for want of an account is signed in to from its row, and retried', async ({ page }) => {
  const error = { kind: 'Unauthorized', message: `${why} Sign in to the site under Accounts, then retry.`, isTransient: false, retryDelay: null, key: 'errors.signIn', arguments: { reason: why } }
  const failed = [
    job('f1', 'Failed', link, 'watch', 0, null, 0, { engine: 'ytdlp', resolver: 'ytdlp', error }),
    job('f2', 'Failed', 'https://example.test/file.iso', 'file.iso', 0, 10, 0, { error: { ...error, key: null } }),
  ]
  await page.route('**/api/v1/jobs', (route) => route.fulfill({ json: failed }))
  const resumed: string[] = []
  await page.route('**/api/v1/jobs/*/resume', (route) => {
    resumed.push(new URL(route.request().url()).pathname)
    return route.fulfill({ status: 204 })
  })
  await page.goto('/transfers')
  const row = page.locator('[data-job="f1"]')
  await expect(row).toContainText(`${why} Sign in to the site under Accounts, then retry.`)
  await expect(row).not.toContainText('--cookies')
  // One whose engine signs in to nothing offers only another try
  await expect(row.getByRole('button', { name: 'Sign in and retry' })).toBeVisible()
  await expect(page.locator('[data-job="f2"]').getByRole('button', { name: 'Sign in and retry' })).toHaveCount(0)
  await settled(page)
  await page.screenshot({ path: `${screenshots}/transfer-needs-sign-in.png` })

  // Declined, it stays as it is
  await row.getByRole('button', { name: 'Sign in and retry' }).click()
  await question(page).getByRole('button', { name: 'Decline' }).click()
  await expect(toast(page, "Couldn't sign in to Video sites (yt-dlp)")).toBeVisible()
  expect(resumed).toEqual([])

  // From its details, too
  await row.getByRole('button', { name: 'watch', exact: true }).click()
  await page.getByRole('dialog', { name: 'watch' }).getByRole('button', { name: 'Sign in and retry' }).click()
  await expect(question(page).getByLabel('Site')).toHaveValue('youtube.com')
  await question(page).getByLabel('Cookies', { exact: true }).fill(cookies('youtube.com'))
  await question(page).getByRole('button', { name: 'Sign in', exact: true }).click()
  await expect.poll(() => resumed).toEqual(['/api/v1/jobs/f1/resume'])
})
