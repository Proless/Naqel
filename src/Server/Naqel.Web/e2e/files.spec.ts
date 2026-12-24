import { expect, test, type APIRequestContext, type Page } from '@playwright/test'
import { ensureLocations, screenshots, servers, settled } from './servers'

// FR-LOC-13 and FR-LOC-14: what's in a location is tidied up, and what's deleted waits in its trash
test.use({ baseURL: servers.actions })

type Job = { id: string; state: string; destination: string; progress: { files: { location: string | null }[] } }
const jobOf = async (request: APIRequestContext, id: string) => (await (await request.get(`/api/v1/jobs/${id}`)).json()) as Job
const namesIn = async (request: APIRequestContext, path = '') =>
  ((await (await request.get(`/api/v1/locations/e2e-files/items?path=${encodeURIComponent(path)}`)).json()) as { path: string }[]).map((item) => item.path)

/** Saves the test file into a folder of the location the tests tidy up. */
async function save(request: APIRequestContext, folder: string, limits?: { maxBytesPerSecond: number }): Promise<string> {
  const added = await request.post('/api/v1/jobs', { data: { reference: 'location://e2e-in/hello.bin', destination: `location://e2e-files/${folder}`, limits } })
  expect(added.status()).toBe(201)
  const { id } = (await added.json()) as Job
  if (!limits) await expect.poll(async () => (await jobOf(request, id)).state, { timeout: 15_000 }).toBe('Completed')
  return id
}

test.beforeEach(async ({ request }) => {
  await ensureLocations(request)
  for (const job of (await (await request.get('/api/v1/jobs')).json()) as Job[]) await request.delete(`/api/v1/jobs/${job.id}?deleteData=true`)
  await request.post('/api/v1/locations', { data: { name: 'e2e-files', kind: 'folder', settings: { path: `${servers.output}/files` } } })
  for (const path of await namesIn(request)) await request.post('/api/v1/locations/e2e-files/items/trash', { data: { path } })
  await request.delete('/api/v1/locations/e2e-files/trash')
})

const item = (page: Page, path: string) => page.locator(`[data-item="${path}"]`)
async function choose(page: Page, path: string, action: string): Promise<void> {
  await item(page, path).getByRole('button', { name: `More for ${path.split('/').pop()}` }).click()
  await page.getByRole('menuitem', { name: action }).click()
}

test('files and folders are made, renamed, moved and deleted, and restored from the trash', async ({ page, request }) => {
  const id = await save(request, 'new/')
  await save(request, '')
  await page.goto('/locations')
  await page.locator('[data-location="e2e-files"]').getByRole('link', { name: 'Files in e2e-files' }).click()
  const files = page.getByTestId('files')
  await expect(files.getByRole('listitem')).toHaveCount(2)
  await expect(item(page, 'hello.bin')).toContainText('2.1 MB')

  // A new folder, whose name is checked, and never over what's there
  await page.getByRole('button', { name: 'New folder' }).click()
  const naming = page.getByRole('dialog', { name: 'New folder' })
  await naming.getByLabel('Name').fill('a/b')
  await naming.getByRole('button', { name: 'Create folder' }).click()
  await expect(naming).toContainText("A name can't contain / or \\.")
  await naming.getByLabel('Name').fill('new')
  await naming.getByRole('button', { name: 'Create folder' }).click()
  await expect(naming).toContainText("There's already something at new")
  await naming.getByLabel('Name').fill('sorted')
  await naming.getByLabel('Name').press('Enter')
  await expect(naming).toHaveCount(0)

  // Renamed, the transfer that saved it knows
  await choose(page, 'new', 'Rename')
  const renaming = page.getByRole('dialog', { name: 'Rename new' })
  await expect(renaming.getByLabel('Name')).toHaveValue('new')
  await renaming.getByLabel('Name').fill('old')
  await renaming.getByRole('button', { name: 'Rename' }).click()
  await expect(item(page, 'old')).toBeVisible()
  expect((await jobOf(request, id)).destination).toBe('location://e2e-files/old/')

  // Two at once into a folder found in a dialog
  await item(page, 'old').getByRole('checkbox').check()
  await item(page, 'hello.bin').getByRole('checkbox').check()
  await expect(files.getByText('2 selected')).toBeVisible()
  await settled(page)
  await page.screenshot({ path: `${screenshots}/files.png` })
  await files.getByRole('button', { name: 'Move…' }).click()
  const finder = page.getByRole('dialog', { name: 'Choose a folder in e2e-files' })
  await finder.getByTestId('location-browser').getByRole('button', { name: 'sorted', exact: true }).click()
  await finder.getByRole('button', { name: 'Use this folder' }).click()
  await expect(page.getByText('Moved 2 files and folders', { exact: true })).toBeVisible()
  await expect(files.getByRole('listitem')).toHaveCount(1)

  // The folder's in the address, and back leads out of it
  await item(page, 'sorted').getByRole('button', { name: 'sorted', exact: true }).click()
  await expect(page).toHaveURL(/\/locations\/e2e-files\?path=sorted$/)
  await expect(files.getByRole('listitem')).toHaveCount(2)
  await page.goBack()
  await expect(item(page, 'sorted')).toBeVisible()
  await page.goForward()

  // Deleted, it can be had back at once, or from the trash
  await choose(page, 'sorted/hello.bin', 'Delete')
  await expect(item(page, 'sorted/hello.bin')).toHaveCount(0)
  await page.getByRole('button', { name: 'Undo' }).click()
  await expect(item(page, 'sorted/hello.bin')).toBeVisible()
  await choose(page, 'sorted/hello.bin', 'Delete')
  await choose(page, 'sorted/old', 'Delete')
  await expect(page.getByText('This folder is empty')).toBeVisible()
  await page.getByRole('button', { name: 'Trash' }).click()
  const trash = page.getByTestId('trash')
  await expect(trash.getByRole('listitem')).toHaveCount(2)
  await settled(page)
  await page.screenshot({ path: `${screenshots}/trash.png` })
  await trash.getByRole('button', { name: 'Restore old' }).click()
  await expect(trash.getByRole('listitem')).toHaveCount(1)
  expect(await namesIn(request, 'sorted')).toEqual(['sorted/old'])

  // For good only once asked
  await trash.getByRole('button', { name: 'Delete hello.bin permanently' }).click()
  const asking = page.getByRole('dialog', { name: 'Delete hello.bin permanently?' })
  await asking.getByRole('button', { name: 'Delete permanently' }).click()
  await expect(page.getByText('The trash is empty')).toBeVisible()
  await expect(page.getByRole('button', { name: 'Empty trash' })).toBeDisabled()

  // The transfer still finds what it saved, to delete it with
  expect((await jobOf(request, id)).progress.files[0]!.location).toContain('/files/sorted/old/hello.bin')
  await request.delete(`/api/v1/jobs/${id}?deleteData=true`)
  expect(await namesIn(request, 'sorted/old')).toEqual([])
})

test('what a transfer not yet completed uses stays, saying which, also on a phone', async ({ page, request }) => {
  await page.setViewportSize({ width: 375, height: 800 })
  const id = await save(request, 'busy/', { maxBytesPerSecond: 50_000 })
  await expect.poll(async () => namesIn(request), { timeout: 15_000 }).toEqual(['busy'])
  await page.goto('/locations/e2e-files')
  await choose(page, 'busy', 'Delete')
  await expect(page.getByText("busy wasn't changed", { exact: true })).toBeVisible()
  await expect(page.getByText(/busy is used by a transfer not yet completed \(.*hello\.bin.*\)/).first()).toBeVisible()
  await expect(item(page, 'busy')).toBeVisible()
  await item(page, 'busy').getByRole('checkbox').check()
  await settled(page)
  await page.screenshot({ path: `${screenshots}/files-phone.png` })
  expect(await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth)).toBeLessThanOrEqual(0)
  await request.delete(`/api/v1/jobs/${id}?deleteData=true`)

  await page.goto('/locations/nowhere')
  await expect(page.getByText("Location nowhere doesn't exist")).toBeVisible()
})
