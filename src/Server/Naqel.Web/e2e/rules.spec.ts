import { expect, test, type APIRequestContext, type Page } from '@playwright/test'
import { ensureLocations, screenshots, servers, settled } from './servers'

// FR-LOC-12: rules say where new transfers go, by their files' type, their site and their labels
test.use({ baseURL: servers.actions })

type Rule = { destination: string; folder: string; types: string[]; sites: string[]; labels: string[]; enabled: boolean }
type Settings = { defaultDestination: string | null; rules: Rule[] }
type Job = { id: string; destination: string; labels: string[] }
const settingsOf = async (request: APIRequestContext) => (await (await request.get('/api/v1/settings')).json()) as Settings
const jobsOf = async (request: APIRequestContext) => (await (await request.get('/api/v1/jobs')).json()) as Job[]
const row = (page: Page, id: string) => page.locator(`[data-job="${id}"]`)

let before: Settings
test.beforeEach(async ({ request }) => {
  await ensureLocations(request)
  for (const job of await jobsOf(request)) await request.delete(`/api/v1/jobs/${job.id}`)
  before = await settingsOf(request)
  await request.put('/api/v1/settings', { data: { ...before, defaultDestination: 'location://e2e-out/', rules: [] } })
})
test.afterEach(({ request }) => request.put('/api/v1/settings', { data: before }))

test('rules are made in the settings, which says what is wrong with one', async ({ page, request }) => {
  await page.goto('/settings/transfers')
  const rules = page.getByTestId('rules')
  await expect(rules).toContainText('No rules yet')

  // Files with a label go into a folder of their type, below one of the label's
  await rules.getByRole('button', { name: 'Add rule' }).click()
  const dialog = page.getByRole('dialog', { name: 'Add rule' })
  await dialog.getByLabel('Labels').fill('work')
  await dialog.getByLabel('Labels').press('Enter')
  await dialog.getByRole('combobox', { name: 'Save to' }).click()
  await page.getByRole('option', { name: /e2e-out/ }).click()
  await dialog.getByRole('textbox', { name: 'Folder' }).fill('sorted')
  await dialog.getByRole('button', { name: 'Label', exact: true }).click()
  await dialog.getByRole('button', { name: 'File type' }).click()
  await expect(dialog.getByRole('textbox', { name: 'Folder' })).toHaveValue('sorted/{label}/{type}')
  await settled(page)
  await page.screenshot({ path: `${screenshots}/rule-dialog.png` })
  await dialog.getByRole('button', { name: 'Add rule' }).click()
  await expect(dialog).toHaveCount(0)

  // Videos and music from a site into a folder of their channel; what isn't right says so
  await rules.getByRole('button', { name: 'Add rule' }).click()
  await dialog.getByRole('combobox', { name: 'File types' }).click()
  await page.getByRole('option', { name: 'Videos' }).click()
  await page.getByRole('option', { name: 'Music' }).click()
  await page.keyboard.press('Escape')
  // Typed and left, a site is taken
  await dialog.getByLabel('Sites').fill('https://www.youtube.com/watch')
  await dialog.getByRole('textbox', { name: 'Folder' }).fill('{chanel}')
  await dialog.getByRole('button', { name: 'Add rule' }).click()
  await expect(dialog.getByRole('alert')).toHaveText("A folder can't have {chanel}")
  await dialog.getByRole('textbox', { name: 'Folder' }).fill('{channel}')
  await dialog.getByRole('button', { name: 'Add rule' }).click()
  await expect(dialog).toHaveCount(0)
  await expect(rules.getByRole('listitem')).toHaveCount(2)
  await expect(rules.getByRole('listitem').nth(1)).toContainText('youtube.com')
  await expect(rules.getByRole('listitem').nth(1)).toContainText('e2e-out/{channel}')
  await settled(page)
  await page.screenshot({ path: `${screenshots}/rules.png`, fullPage: true })
  expect((await settingsOf(request)).rules).toEqual([
    { destination: 'location://e2e-out/', folder: 'sorted/{label}/{type}', types: [], sites: [], labels: ['work'], enabled: true },
    { destination: 'location://e2e-out/', folder: '{channel}', types: ['Video', 'Audio'], sites: ['youtube.com'], labels: [], enabled: true },
  ])

})

test('New goes by the rules, unless a location is chosen, and offers their labels', async ({ page, request }) => {
  const byLabel = { destination: 'location://e2e-out/', folder: 'sorted/{label}/{type}', types: [], sites: [], labels: ['work'], enabled: true }
  await request.put('/api/v1/settings', { data: { ...(await settingsOf(request)), rules: [byLabel] } })
  // Also when it opens with the page, before the settings are there
  await page.goto('/transfers?add=location%3A%2F%2Fe2e-in%2Fhello.bin')
  const adding = page.getByRole('dialog', { name: 'New transfer' })
  const saveTo = adding.getByRole('combobox', { name: 'Save to' })
  await expect(saveTo).toContainText('By your rules')
  await expect(adding.getByRole('textbox', { name: 'Folder' })).toHaveCount(0)
  await expect(adding.getByLabel('Links')).toHaveValue('location://e2e-in/hello.bin')
  await adding.getByRole('button', { name: 'work', exact: true }).click()
  await settled(page)
  await page.screenshot({ path: `${screenshots}/new-by-rules.png` })
  await adding.getByRole('button', { name: 'Add download' }).click()
  await expect(adding).toHaveCount(0)
  await expect.poll(async () => (await jobsOf(request)).map((job) => [job.destination, job.labels])).toEqual([['location://e2e-out/sorted/work/Programs/', ['work']]])
  const placed = (await jobsOf(request))[0]!
  await expect(row(page, placed.id).getByText('Completed', { exact: true })).toBeVisible({ timeout: 15_000 })
  await expect(row(page, placed.id)).toContainText('location://e2e-out/sorted/work/Programs/')
  await row(page, placed.id).getByRole('button', { name: 'hello.bin', exact: true }).click()
  await expect(page.getByTestId('details')).toContainText('By your rules')
  await page.keyboard.press('Escape')

  await page.getByRole('button', { name: /^New\b/ }).click()
  await adding.getByLabel('Links').fill('location://e2e-in/hello.bin')
  await adding.getByRole('button', { name: 'work', exact: true }).click()
  await saveTo.click()
  await page.getByRole('option', { name: /e2e-out/ }).click()
  await adding.getByRole('textbox', { name: 'Folder' }).fill('chosen')
  await adding.getByRole('button', { name: 'Add download' }).click()
  await expect(adding).toHaveCount(0)
  await expect.poll(async () => (await jobsOf(request)).map((job) => job.destination)).toContain('location://e2e-out/chosen/')
})

test('rules are moved, turned off, edited and removed, and one whose location is gone says so', async ({ page, request }) => {
  await request.post('/api/v1/locations', { data: { name: 'e2e-gone', kind: 'folder', settings: { path: servers.output } } })
  const rule = (values: Partial<Rule>): Rule => ({ destination: 'location://e2e-out/', folder: '', types: [], sites: [], labels: [], enabled: true, ...values })
  await request.put('/api/v1/settings', { data: { ...(await settingsOf(request)), rules: [rule({ folder: 'one', types: ['Video'] }), rule({ folder: 'two', destination: 'location://e2e-gone/' })] } })
  await request.delete('/api/v1/locations/e2e-gone')

  await page.goto('/settings/transfers')
  const items = page.getByTestId('rules').getByRole('listitem')
  await expect(items.nth(1)).toContainText("Its location doesn't exist anymore")
  await expect(items.nth(1)).toContainText('Every transfer')
  await items.nth(1).getByRole('button', { name: 'Move up: Every transfer' }).click()
  await expect(items.nth(0)).toContainText('e2e-gone/two')
  await items.nth(0).getByRole('switch').click()
  await expect.poll(async () => (await settingsOf(request)).rules.map((each) => [each.folder, each.enabled])).toEqual([['two', false], ['one', true]])
  await expect(items.nth(0).getByRole('switch')).toBeEnabled()

  await items.nth(1).getByRole('button', { name: 'Edit: Videos' }).click()
  const dialog = page.getByRole('dialog', { name: 'Edit rule' })
  await expect(dialog.getByRole('textbox', { name: 'Folder' })).toHaveValue('one')
  await dialog.getByRole('textbox', { name: 'Folder' }).fill('films')
  await dialog.getByRole('button', { name: 'Save' }).click()
  await expect(items.nth(1)).toContainText('e2e-out/films')
  await items.nth(0).getByRole('button', { name: 'Remove: Every transfer' }).click()
  await expect(items).toHaveCount(1)
  expect((await settingsOf(request)).rules.map((each) => each.folder)).toEqual(['films'])

  // On a phone too, without scrolling sideways
  await page.setViewportSize({ width: 375, height: 800 })
  await settled(page)
  await page.screenshot({ path: `${screenshots}/rules-phone.png`, fullPage: true })
  expect(await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth)).toBeLessThanOrEqual(0)
})
