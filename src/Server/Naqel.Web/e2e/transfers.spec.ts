import { expect, test } from '@playwright/test'
import { screenshots, servers, setAppearance, settled } from './servers'

test.use({ baseURL: servers.open })

test('downloads show, change and go as they happen, with a toast when one finishes', async ({ page, request }) => {
  await page.goto('/')

  await expect(page).toHaveURL(/\/transfers$/)
  await expect(page.getByTestId('no-password')).toBeVisible()
  await expect(page.getByTestId('status')).toHaveText('Connected')
  await expect(page.getByText('No transfers yet')).toBeVisible()
  await expect(page).toHaveTitle('Transfers – Naqel')

  // A transfer added elsewhere, through the API, shows up without reloading and follows its transfer to the end
  for (const [name, path] of [['e2e-in', servers.input], ['e2e-out', servers.output]]) {
    const added = await request.post('/api/v1/locations', { data: { name, kind: 'folder', settings: { path } } })
    expect(added.ok()).toBeTruthy()
  }
  const added = await request.post('/api/v1/transfers', {
    data: { reference: 'location://e2e-in/hello.bin', destination: 'location://e2e-out/', labels: ['e2e'] },
  })
  expect(added.status()).toBe(201)
  const transfer = (await added.json()) as { id: string }

  const row = page.locator(`[data-transfer="${transfer.id}"]`)
  await expect(row).toBeVisible()
  await expect(row.getByText('hello.bin')).toBeVisible()
  const completed = page.getByTestId('group-completed')
  await expect(completed.locator(`[data-transfer="${transfer.id}"]`)).toBeVisible({ timeout: 15_000 })
  await expect(row).toContainText('e2e-in')
  await expect(row).toContainText('e2e-out')
  await expect(row).toContainText('2.1 MB')
  // One that's over has no progress bar
  await expect(row.getByRole('progressbar')).toHaveCount(0)
  await expect(page.getByText('hello.bin completed', { exact: true })).toBeVisible()
  await settled(page)
  await page.screenshot({ path: `${screenshots}/transfers-light.png` })

  // The toast's action shows its group by itself, with the others beside it
  await page.getByRole('button', { name: 'Show' }).click()
  await expect(page).toHaveURL(/\/transfers\?group=completed$/)
  const groups = page.getByTestId('groups')
  await expect(groups.getByRole('link', { name: 'Completed 1' })).toHaveAttribute('aria-current', 'page')
  await expect(row).toBeVisible()
  await groups.getByRole('link', { name: /^In progress/ }).click()
  await expect(page.getByText('No transfers in progress')).toBeVisible()
  await expect(row).toHaveCount(0)

  // Removed elsewhere, it goes here too
  await groups.getByRole('link', { name: 'Overview' }).click()
  await expect(row).toBeVisible()
  expect((await request.delete(`/api/v1/transfers/${transfer.id}`)).ok()).toBeTruthy()
  await expect(page.locator(`[data-transfer="${transfer.id}"]`)).toHaveCount(0)
})

test("light or dark follows the system until it's switched, which every browser then shows", async ({ page, browser, request }) => {
  try {
    await page.emulateMedia({ colorScheme: 'light' })
    await page.goto('/transfers')
    const html = page.locator('html')
    await expect(html).not.toHaveClass(/\bdark\b/)

    await page.getByRole('button', { name: 'Switch to dark mode' }).click()

    await expect(html).toHaveClass(/\bdark\b/)
    await page.reload()
    await expect(html).toHaveClass(/\bdark\b/)
    // It's one of Naqel's settings, not this browser's: another, on a light system, shows it dark too
    const other = await browser.newPage({ colorScheme: 'light', baseURL: servers.open })
    await other.goto('/transfers')
    await expect(other.locator('html')).toHaveClass(/\bdark\b/)
    await other.close()
    await expect(page.getByText('No transfers yet')).toBeVisible()
    await settled(page)
    await page.screenshot({ path: `${screenshots}/transfers-dark.png` })
    await page.getByRole('button', { name: 'Switch to light mode' }).click()
    await expect(html).not.toHaveClass(/\bdark\b/)
  } finally {
    await setAppearance(request, { scheme: 'System' })
  }
})
