import { expect, test } from '@playwright/test'
import { screenshots, servers } from './servers'

test.use({ baseURL: servers.open })

test('a server without a password says so, and its downloads show and change as they happen', async ({ page, request }) => {
  await page.goto('/')

  await expect(page).toHaveURL(/\/downloads\/all$/)
  await expect(page.getByTestId('no-password')).toBeVisible()
  await expect(page.getByTestId('status')).toHaveText('Connected')
  await expect(page.getByText('No downloads yet')).toBeVisible()

  // A job added elsewhere, through the API, shows up without reloading and follows its job to the end
  for (const [name, path] of [['e2e-in', servers.input], ['e2e-out', servers.output]]) {
    const added = await request.post('/api/v1/locations', { data: { name, kind: 'folder', settings: { path } } })
    expect(added.ok()).toBeTruthy()
  }
  const added = await request.post('/api/v1/jobs', {
    data: { reference: 'location://e2e-in/hello.bin', destination: 'location://e2e-out/', labels: ['e2e'] },
  })
  expect(added.status()).toBe(201)
  const job = (await added.json()) as { id: string }

  const card = page.locator(`[data-job="${job.id}"]`)
  await expect(card).toBeVisible()
  await expect(card.getByText('hello.bin')).toBeVisible()
  await expect(card.getByText('Completed')).toBeVisible({ timeout: 15_000 })
  await expect(card.getByText('2 MB of 2 MB')).toBeVisible()
  await page.screenshot({ path: `${screenshots}/downloads.png` })

  // The side bar counts and filters them
  const menu = page.locator('.n-menu')
  await expect(menu.getByRole('link', { name: /Completed\s*1/ })).toBeVisible()
  await menu.getByRole('link', { name: /Active/ }).click()
  await expect(page).toHaveURL(/\/downloads\/active$/)
  await expect(page.getByText('None here')).toBeVisible()
  await menu.getByRole('link', { name: /Completed/ }).click()
  await expect(page.locator(`[data-job="${job.id}"]`)).toBeVisible()

  // Removed elsewhere, it goes here too
  expect((await request.delete(`/api/v1/jobs/${job.id}`)).ok()).toBeTruthy()
  await expect(page.locator(`[data-job="${job.id}"]`)).toHaveCount(0)
})

test('a section that comes later says so', async ({ page }) => {
  await page.goto('/plugins')

  await expect(page.getByRole('heading', { name: 'Plugins' })).toBeVisible()
  await expect(page.getByText(/come to the web UI next/)).toBeVisible()
})
