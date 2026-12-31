import { expect, test, type APIRequestContext, type Page } from '@playwright/test'
import { queuedTransfers } from './transfers'
import { ensureLocations, servers } from './servers'

// One group of the transfers by itself: a table, however long, and what's done with several of them at once
test.use({ baseURL: servers.actions })

const rows = (page: Page) => page.locator('[data-transfer]')
const box = (page: Page, name: string) => page.getByRole('checkbox', { name: `Select ${name}`, exact: true })
const selection = (page: Page) => page.getByTestId('selection')

type Listed = { id: string; state: string }
const list = async (request: APIRequestContext) => (await (await request.get('/api/v1/transfers')).json()) as Listed[]

test.beforeEach(async ({ request }) => {
  await ensureLocations(request)
  const removed = await request.post('/api/v1/transfers/remove', { data: (await list(request)).map(({ id }) => id) })
  expect(await removed.json()).toEqual([])
})

test('several transfers are selected, paused, resumed and removed together', async ({ page, request }) => {
  // Slow enough to still run at the end; three at a time, as the settings have it
  const added = await request.post('/api/v1/transfers/batch', {
    data: Array.from({ length: 6 }, () => ({ reference: 'location://e2e-in/hello.bin', destination: 'location://e2e-out/', limits: { maxBytesPerSecond: 50_000 } })),
  })
  expect(added.ok()).toBeTruthy()
  const states = async () => (await list(request)).map(({ state }) => (state === 'Paused' || state === 'Queued' ? state : 'Running'))
  await expect.poll(states).toEqual(['Running', 'Running', 'Running', 'Queued', 'Queued', 'Queued'])

  await page.goto('/transfers?group=in-progress')
  await expect(rows(page)).toHaveCount(3)
  await expect(page.getByRole('heading', { name: 'In progress' })).toBeVisible()
  await expect(selection(page)).toHaveCount(0)
  await page.getByRole('checkbox', { name: 'Select all 3' }).click()
  await expect(selection(page)).toContainText('3 selected')
  await expect(selection(page).getByRole('button', { name: 'Resume' })).toHaveCount(0)
  await selection(page).getByRole('button', { name: 'Pause' }).click()
  // Those that waited start in their places
  await expect.poll(states).toEqual(['Paused', 'Paused', 'Paused', 'Running', 'Running', 'Running'])
  await expect(rows(page)).toHaveCount(3)
  await expect(selection(page)).toHaveCount(0)

  // Those paused go on in the queue; with Shift, all from the last one selected to this are
  await page.getByTestId('groups').getByRole('link', { name: /^Queue/ }).click()
  await expect(rows(page)).toHaveCount(3)
  await rows(page).nth(0).getByRole('checkbox').click()
  await rows(page).nth(2).getByRole('checkbox').click({ modifiers: ['Shift'] })
  await expect(selection(page)).toContainText('3 selected')
  await rows(page).nth(1).getByRole('checkbox').click()
  await expect(selection(page)).toContainText('2 selected')
  await selection(page).getByRole('button', { name: 'Resume' }).click()
  await expect.poll(states).toEqual(['Queued', 'Paused', 'Queued', 'Running', 'Running', 'Running'])
  await selection(page).getByRole('button', { name: 'Clear selection' }).click()
  await expect(page.getByRole('heading', { name: 'Queue' })).toBeVisible()

  await page.getByRole('checkbox', { name: 'Select all 3' }).click()
  await selection(page).getByRole('button', { name: 'Remove' }).click()
  const dialog = page.getByRole('dialog', { name: 'Remove 3 transfers?' })
  await dialog.getByRole('button', { name: 'Remove', exact: true }).click()
  await expect(page.getByText('The queue is empty')).toBeVisible()
  await expect.poll(states).toEqual(['Running', 'Running', 'Running'])
})

test('thousands of transfers are a table that draws those in view, all selected in one step', async ({ page }) => {
  const transfers = queuedTransfers(5000)
  await page.route('**/api/v1/transfers', (route) => route.fulfill({ json: transfers }))
  const paused: string[][] = []
  await page.route('**/api/v1/transfers/pause', (route) => {
    paused.push(route.request().postDataJSON() as string[])
    return route.fulfill({ json: [{ transferId: 'q0', error: { code: 'InvalidState', message: 'It completed already', key: null, arguments: {}, service: null } }] })
  })
  await page.goto('/transfers?group=queue')
  const table = page.getByRole('table', { name: 'Queue' })
  await expect(table).toHaveAttribute('aria-rowcount', '5001')
  // The next to start is first
  await expect(rows(page).first()).toContainText('part-0.parquet')
  expect(await rows(page).count()).toBeLessThan(80)

  // From the first to the last, which is drawn once it's scrolled to; what's selected stays in sight
  await box(page, 'part-1.parquet').click()
  await page.evaluate(() => window.scrollTo(0, document.documentElement.scrollHeight))
  await expect(rows(page).last()).toContainText('part-4999.parquet')
  await expect(rows(page).last()).toHaveAttribute('aria-rowindex', '5001')
  expect(await rows(page).count()).toBeLessThan(80)
  await expect(selection(page)).toBeInViewport()
  await box(page, 'part-4999.parquet').click({ modifiers: ['Shift'] })
  await expect(selection(page)).toContainText('4,999 selected')
  await selection(page).getByRole('button', { name: 'Select all 5,000' }).click()
  await expect(selection(page)).toContainText('5,000 selected')

  // One request for all that can be paused, and one toast for those that couldn't
  await selection(page).getByRole('button', { name: 'Pause' }).click()
  await expect(page.getByText("Couldn't pause the transfer", { exact: true })).toBeVisible()
  await expect(page.getByText('It completed already', { exact: true })).toBeVisible()
  expect(paused.map((ids) => ids.length)).toEqual([4900])

  // Filtered, only what's still listed is selected
  await page.getByRole('textbox', { name: 'Filter by name' }).fill('part-499')
  await expect(selection(page)).toContainText('11 selected')
})
