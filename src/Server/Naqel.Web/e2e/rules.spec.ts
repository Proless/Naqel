import { expect, test, type APIRequestContext, type Page } from '@playwright/test'
import { itemsIn, newOf, pasteLinks, sendTo } from './new'
import { ensureLocations, screenshots, servers, settled } from './servers'

// Rules say where new transfers go, by their files' type, their site and their labels
test.use({ baseURL: servers.actions })

type Rule = { destination: string; folder: string; types: string[]; sites: string[]; labels: string[]; enabled: boolean }
type Settings = { defaultDestination: string | null; rules: Rule[] }
type Transfer = { id: string; destination: string; labels: string[] }
const settingsOf = async (request: APIRequestContext) => (await (await request.get('/api/v1/settings')).json()) as Settings
const transfersOf = async (request: APIRequestContext) => (await (await request.get('/api/v1/transfers')).json()) as Transfer[]
const row = (page: Page, id: string) => page.locator(`[data-transfer="${id}"]`)

let before: Settings
test.beforeEach(async ({ request }) => {
  await ensureLocations(request)
  for (const transfer of await transfersOf(request)) await request.delete(`/api/v1/transfers/${transfer.id}`)
  before = await settingsOf(request)
  await request.put('/api/v1/settings', { data: { ...before, defaultDestination: 'location://e2e-out/', rules: [] } })
})
test.afterEach(({ request }) => request.put('/api/v1/settings', { data: before }))

test('rules are made in the settings, which says what is wrong with one', async ({ page, request }) => {
  await page.goto('/settings/transfers')
  const rules = page.getByTestId('rules')
  await expect(rules).toContainText('No rules. All transfers are saved to the default location')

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
  await expect(dialog.getByRole('alert')).toHaveText('Unknown placeholder in folder: {chanel}')
  await dialog.getByRole('textbox', { name: 'Folder' }).fill('{channel}')
  await dialog.getByRole('button', { name: 'Add rule' }).click()
  await expect(dialog).toHaveCount(0)
  await expect(rules.getByRole('listitem')).toHaveCount(2)
  await expect(rules.getByRole('listitem').nth(1)).toContainText('youtube.com')
  await expect(rules.getByRole('listitem').nth(1)).toContainText('e2e-out/{channel}')
  await settled(page)
  await page.screenshot({ path: `${screenshots}/rules.png`, fullPage: true })
  expect((await settingsOf(request)).rules).toEqual([
    { destination: 'location://e2e-out/', folder: 'sorted/{label}/{type}', types: [], sites: [], locations: [], transferTypes: [], labels: ['work'], enabled: true, hasPassword: false },
    { destination: 'location://e2e-out/', folder: '{channel}', types: ['Video', 'Audio'], sites: ['youtube.com'], locations: [], transferTypes: [], labels: [], enabled: true, hasPassword: false },
  ])
})

test('New goes by the rules, unless a location is chosen, and offers their labels', async ({ page, request }) => {
  const byLabel = { destination: 'location://e2e-out/', folder: 'sorted/{label}/{type}', types: [], sites: [], labels: ['work'], enabled: true }
  await request.put('/api/v1/settings', { data: { ...(await settingsOf(request)), rules: [byLabel] } })
  // Also when it opens with the page, before the settings are there
  await page.goto('/transfers?add=location%3A%2F%2Fe2e-in%2Fhello.bin')
  const adding = newOf(page)
  await expect(adding.getByRole('combobox', { name: 'To', exact: true })).toContainText('Use rules')
  await expect(adding.getByRole('textbox', { name: 'Folder' })).toHaveCount(0)
  await expect.poll(itemsIn(page)).toEqual(['location://e2e-in/hello.bin'])
  await adding.getByRole('button', { name: 'work', exact: true }).click()
  await settled(page)
  await page.screenshot({ path: `${screenshots}/new-by-rules.png` })
  await adding.getByRole('button', { name: 'Add transfer' }).click()
  await expect(adding).toHaveCount(0)
  await expect.poll(async () => (await transfersOf(request)).map((transfer) => [transfer.destination, transfer.labels])).toEqual([['location://e2e-out/sorted/work/Programs/', ['work']]])
  const placed = (await transfersOf(request))[0]!
  await expect(row(page, placed.id)).toHaveAttribute('data-state', 'Completed', { timeout: 15_000 })
  await expect(row(page, placed.id)).toContainText('e2e-out / sorted/work/Programs')
  await row(page, placed.id).getByRole('button', { name: 'hello.bin', exact: true }).click()
  await expect(page.getByTestId('details')).toContainText('Set by rules')
  await page.keyboard.press('Escape')

  await pasteLinks(page, 'location://e2e-in/hello.bin')
  await adding.getByRole('button', { name: 'work', exact: true }).click()
  await sendTo(page, /e2e-out/)
  await adding.getByRole('textbox', { name: 'Folder' }).fill('chosen')
  await adding.getByRole('button', { name: 'Add transfer' }).click()
  await expect(adding).toHaveCount(0)
  await expect.poll(async () => (await transfersOf(request)).map((transfer) => transfer.destination)).toContain('location://e2e-out/chosen/')
})
