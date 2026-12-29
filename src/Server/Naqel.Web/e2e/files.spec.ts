import { readFile } from 'node:fs/promises'
import { expect, test, type APIRequestContext, type Page } from '@playwright/test'
import { ensureLocations, screenshots, servers, settled } from './servers'

// FR-LOC-13, FR-LOC-14, FR-LOC-20 and FR-LOC-22: what's in a location is tidied up, copied, moved and saved on the user's device, and what's
// deleted waits in its trash
test.use({ baseURL: servers.actions })

type Job = { id: string; state: string; destination: string; progress: { files: { location: string | null }[] } }
const jobOf = async (request: APIRequestContext, id: string) => (await (await request.get(`/api/v1/jobs/${id}`)).json()) as Job
const namesIn = async (request: APIRequestContext, path = '', location = 'e2e-files') =>
  ((await (await request.get(`/api/v1/locations/${location}/items?path=${encodeURIComponent(path)}`)).json()) as { path: string }[]).map((item) => item.path)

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
  await expect(naming).toContainText("new already exists")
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
  await files.getByRole('button', { name: 'Move to…' }).click()
  const finder = page.getByRole('dialog', { name: 'Move 2 files and folders' })
  await expect(finder).toContainText('old is already in this folder')
  await expect(finder.getByRole('button', { name: 'Move here' })).toBeDisabled()
  await finder.getByTestId('location-browser').getByRole('button', { name: 'sorted', exact: true }).click()
  await finder.getByRole('button', { name: 'Move here' }).click()
  await expect(page.getByText('Moved 2 files and folders', { exact: true })).toBeVisible()
  await expect(files.getByRole('listitem')).toHaveCount(1)

  // The folder's in the address, and back leads out of it
  await item(page, 'sorted').getByRole('button', { name: 'sorted', exact: true }).click()
  await expect(page).toHaveURL(/\/locations\/e2e-files\?path=sorted$/)
  await expect(files.getByRole('listitem')).toHaveCount(2)
  await page.goBack()
  await expect(item(page, 'sorted')).toBeVisible()
  await page.goForward()

  // Saved on the user's device by the browser, a folder as a ZIP file, and so are several at once
  const saved = async (path: string | null) => {
    const save = path ? choose(page, path, 'Save to this device') : page.getByRole('button', { name: 'Save to this device' }).click()
    const [download] = await Promise.all([page.waitForEvent('download'), save])
    return { name: download.suggestedFilename(), content: await readFile(await download.path()) }
  }
  const file = await saved('sorted/hello.bin')
  expect([file.name, file.content.length]).toEqual(['hello.bin', 2_097_152])
  const folder = await saved('sorted/old')
  expect([folder.name, folder.content.subarray(0, 4).toString('latin1')]).toEqual(['old.zip', 'PK\x03\x04'])
  expect(folder.content.includes(file.content)).toBe(true)
  await page.getByRole('checkbox', { name: 'Select all' }).click()
  const both = await saved(null)
  expect([both.name, both.content.length > folder.content.length + file.content.length]).toEqual(['sorted.zip', true])
  await expect(page.getByRole('button', { name: 'Save to this device' })).toHaveCount(0)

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

test('files and folders are copied and moved to another location, one or several at once', async ({ page, request }) => {
  await request.post('/api/v1/locations', { data: { name: 'e2e-archive', kind: 'folder', settings: { path: `${servers.output}/archive` } } })
  for (const path of await namesIn(request, '', 'e2e-archive')) await request.post('/api/v1/locations/e2e-archive/items/trash', { data: { path } })
  await save(request, 'films/')
  await save(request, '')
  await page.goto('/locations/e2e-files')
  const files = page.getByTestId('files')

  // A folder is copied beside itself, with a number, but not into itself
  await choose(page, 'films', 'Copy to…')
  const finder = page.getByRole('dialog', { name: 'Copy films' })
  await finder.getByTestId('location-browser').getByRole('button', { name: 'films', exact: true }).click()
  await expect(finder).toContainText("films can't be copied into itself")
  await finder.getByTestId('location-browser').getByRole('button', { name: 'e2e-files', exact: true }).click()
  await finder.getByRole('button', { name: 'Copy here' }).click()
  await expect(page.getByText('Copying films', { exact: true })).toBeVisible()
  // It shows once it's there, without the page being asked
  await expect(item(page, 'films (1)')).toBeVisible({ timeout: 15_000 })
  expect(await namesIn(request, 'films (1)')).toEqual(['films (1)/hello.bin'])

  // Two at once to a new folder of another location, from which they're gone then
  await item(page, 'films').getByRole('checkbox').check()
  await item(page, 'hello.bin').getByRole('checkbox').check()
  await files.getByRole('button', { name: 'Move to…' }).click()
  const moving = page.getByRole('dialog', { name: 'Move 2 files and folders' })
  await moving.getByTestId('folder-location').click()
  await page.getByRole('option', { name: 'e2e-archive' }).click()
  await moving.getByLabel('New folder').fill('kept')
  await settled(page)
  await page.screenshot({ path: `${screenshots}/files-move.png` })
  await moving.getByRole('button', { name: 'Move here' }).click()
  await expect(page.getByText('Moving 2 files and folders', { exact: true })).toBeVisible()
  await expect(files.getByRole('listitem')).toHaveCount(1, { timeout: 15_000 })
  expect(await namesIn(request)).toEqual(['films (1)'])
  expect((await namesIn(request, 'kept', 'e2e-archive')).sort()).toEqual(['kept/films', 'kept/hello.bin'])
  expect(await namesIn(request, 'kept/films', 'e2e-archive')).toEqual(['kept/films/hello.bin'])

  // They're transfers, whose files stay when they're removed
  await page.getByRole('button', { name: 'Show transfers' }).first().click()
  await expect(page).toHaveURL(/\/transfers/)
  const moved = page.locator('[data-type="move"]')
  await expect(moved).toHaveCount(2)
  await moved.first().getByRole('button', { name: /^More/ }).click()
  await expect(page.getByRole('menuitem', { name: 'Remove and delete files' })).toHaveCount(0)
  await page.getByRole('menuitem', { name: 'Remove from list' }).click()
  const removing = page.getByRole('dialog')
  await expect(removing).toContainText('Moved files are kept.')
  await expect(removing.getByRole('checkbox')).toHaveCount(0)
  await removing.getByRole('button', { name: 'Remove' }).click()
  await expect(moved).toHaveCount(1)
  expect(await namesIn(request, 'kept', 'e2e-archive')).toHaveLength(2)
})

test('what a transfer not yet completed uses stays, saying which, also on a phone', async ({ page, request }) => {
  await page.setViewportSize({ width: 375, height: 800 })
  const id = await save(request, 'busy/', { maxBytesPerSecond: 50_000 })
  await expect.poll(async () => namesIn(request), { timeout: 15_000 }).toEqual(['busy'])
  await page.goto('/locations/e2e-files')
  await choose(page, 'busy', 'Delete')
  await expect(page.getByText("Couldn't change busy", { exact: true })).toBeVisible()
  await expect(page.getByText(/busy is used by a transfer not yet completed \(.*hello\.bin.*\)/).first()).toBeVisible()
  await expect(item(page, 'busy')).toBeVisible()
  await item(page, 'busy').getByRole('checkbox').check()
  await settled(page)
  await page.screenshot({ path: `${screenshots}/files-phone.png` })
  expect(await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth)).toBeLessThanOrEqual(0)

  // The dialog says so before it's moved, as long as the transfer uses it
  await choose(page, 'busy', 'Move to…')
  const moving = page.getByRole('dialog', { name: 'Move busy' })
  await moving.getByLabel('New folder').fill('elsewhere')
  await expect(moving).toContainText("Can't be moved: in use by hello.bin, which isn't completed yet.")
  await expect(moving.getByRole('button', { name: 'Move here' })).toBeDisabled()
  await settled(page)
  await page.screenshot({ path: `${screenshots}/files-in-use-phone.png` })
  await request.delete(`/api/v1/jobs/${id}?deleteData=true`)
  await expect(moving.getByRole('button', { name: 'Move here' })).toBeEnabled()

  await page.goto('/locations/nowhere')
  await expect(page.getByText("Location nowhere doesn't exist")).toBeVisible()
})
