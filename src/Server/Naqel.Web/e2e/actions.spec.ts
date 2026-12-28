import { expect, test, type APIRequestContext, type Page } from '@playwright/test'
import { takeAdded } from './jobs'
import { chooseFiles, itemIn, itemsIn, newOf, pasteLinks, sendTo } from './new'
import { ensureLocations, screenshots, servers, settled } from './servers'

test.use({ baseURL: servers.actions })

/** A download that takes about 40 s, at 50 KB/s, so it can be paused and resumed while it runs */
async function slowJob(request: APIRequestContext): Promise<string> {
  const added = await request.post('/api/v1/jobs', {
    data: { reference: 'location://e2e-in/hello.bin', destination: 'location://e2e-out/', limits: { maxBytesPerSecond: 50_000 } },
  })
  expect(added.status()).toBe(201)
  return ((await added.json()) as { id: string }).id
}

async function removeAll(request: APIRequestContext): Promise<void> {
  for (const job of (await (await request.get('/api/v1/jobs')).json()) as { id: string }[]) {
    await request.delete(`/api/v1/jobs/${job.id}`)
  }
}

const row = (page: Page, id: string) => page.locator(`[data-job="${id}"]`)

test.beforeEach(async ({ request }) => {
  await ensureLocations(request)
  await removeAll(request)
})

test('a transfer waits for room on a full disk, saying how much it lacks, and goes on once there is some', async ({ page, request }) => {
  // A disk of 3 MB, with room for one of the files
  await request.post('/api/v1/locations', { data: { name: 'e2e-small', kind: 'folder', settings: { path: servers.small } } })
  const add = async () => {
    const added = await request.post('/api/v1/jobs', { data: { reference: 'location://e2e-in/hello.bin', destination: 'location://e2e-small/' } })
    expect(added.status()).toBe(201)
    return ((await added.json()) as { id: string }).id
  }
  await page.goto('/transfers')
  const first = await add()
  await expect(row(page, first)).toHaveAttribute('data-state', 'Completed', { timeout: 15_000 })
  const second = await add()
  await expect(row(page, second)).toContainText('Waiting for disk space')
  await row(page, second).getByRole('button', { name: 'hello.bin', exact: true }).click()
  await expect(page.getByTestId('details')).toContainText(/Waiting for disk space: \d.* needed, \d.* available/)
  await settled(page)
  await page.screenshot({ path: `${screenshots}/waits-for-space.png` })
  await page.keyboard.press('Escape')
  await expect(page.getByTestId('details')).toHaveCount(0)

  // Removing one has those that wait looked at again
  await request.delete(`/api/v1/jobs/${first}?deleteData=true`)
  await expect(row(page, second)).toHaveAttribute('data-state', 'Completed', { timeout: 15_000 })
  await request.delete(`/api/v1/jobs/${second}?deleteData=true`)
})

test('New adds links to a location, and keeps those it could not add with why', async ({ page, request }) => {
  await page.goto('/transfers')
  await expect(page.getByText('No transfers yet')).toBeVisible()

  // N opens it, as the button does
  await page.keyboard.press('n')
  const adding = newOf(page)
  await expect(adding).toBeVisible()
  await expect(adding.getByLabel('From')).toBeFocused()
  await expect(adding.getByLabel('From')).toHaveValue('')
  await adding.getByRole('button', { name: 'Add transfer' }).click()
  await expect(adding.getByRole('alert')).toHaveText('Enter a link or choose a file.')

  // A link typed is one of them on Enter; what isn't one stays, saying so
  await adding.getByLabel('From').fill('location://e2e-in/hello.bin')
  await adding.getByLabel('From').press('Enter')
  await expect(adding.getByRole('alert')).toHaveCount(0)
  await adding.getByLabel('From').fill('hello')
  await adding.getByLabel('From').press('Enter')
  await expect(adding.getByRole('alert')).toHaveText('“hello” isn\'t a valid link.')
  await adding.getByLabel('From').fill('nothing://handles/this')
  await adding.getByLabel('From').press('Enter')
  await expect.poll(itemsIn(page)).toEqual(['location://e2e-in/hello.bin', 'nothing://handles/this'])
  await sendTo(page, /e2e-out/)
  await expect(adding.getByTestId('new-total')).toHaveText('2 transfers')
  await settled(page)
  await page.screenshot({ path: `${screenshots}/new-transfer.png` })
  await adding.getByRole('button', { name: 'Add 2 transfers' }).click()

  await expect(page.getByText('Added a transfer', { exact: true })).toBeVisible()
  await expect.poll(itemsIn(page)).toEqual(['nothing://handles/this'])
  await expect(itemIn(page).getByRole('alert')).toBeVisible()
  await adding.getByRole('button', { name: 'Cancel' }).click()
  await expect(adding).toHaveCount(0)

  const jobs = (await (await request.get('/api/v1/jobs')).json()) as { id: string; destination: string }[]
  expect(jobs).toHaveLength(1)
  expect(jobs[0]!.destination).toBe('location://e2e-out/')
  await expect(row(page, jobs[0]!.id)).toHaveAttribute('data-state', 'Completed', { timeout: 15_000 })

  // A link pasted into the bar, or typed there, opens New with it
  await pasteLinks(page, 'location://e2e-in/hello.bin')
  await expect.poll(itemsIn(page)).toEqual(['location://e2e-in/hello.bin'])
  await adding.getByRole('button', { name: 'Close' }).click()
  await page.getByLabel('From').fill('location://e2e-in/hello.bin')
  await page.getByLabel('From').press('Enter')
  await expect.poll(itemsIn(page)).toEqual(['location://e2e-in/hello.bin'])
})

test("New says in the UI's language that Naqel can't be reached, and adds the links once it can", async ({ page }) => {
  await page.goto('/transfers')
  await expect(page.getByText('No transfers yet')).toBeVisible()
  const adding = newOf(page)
  await pasteLinks(page, 'location://e2e-in/hello.bin')
  await page.route('**/api/v1/jobs/batch', (route) => route.abort('connectionrefused'))
  await adding.getByRole('button', { name: 'Add transfer' }).click()

  // Not the browser's own "Failed to fetch"
  await expect(adding.getByText("Can't reach Naqel. Check the connection, then try again.")).toBeVisible()
  await expect.poll(itemsIn(page)).toEqual(['location://e2e-in/hello.bin'])

  await page.unroute('**/api/v1/jobs/batch')
  await adding.getByRole('button', { name: 'Add transfer' }).click()
  await expect(adding).toBeHidden()
  await expect(page.locator('[data-job]')).toHaveCount(1)
})

test('New keeps where they go that was chosen while it was still loading', async ({ page }) => {
  await page.goto('/transfers')
  await expect(page.getByText('No transfers yet')).toBeVisible()
  // The locations are listed anew as it opens, on a slow line
  let letGo = () => {}
  const going = new Promise<void>((resolve) => (letGo = resolve))
  await page.route('**/api/v1/locations', async (route) => {
    await going
    await route.continue()
  })
  await page.getByTestId('new-transfer').click()
  const adding = newOf(page)
  const to = adding.getByRole('combobox', { name: 'To', exact: true })
  await sendTo(page, /e2e-out/)
  await expect(to).toContainText('e2e-out')
  await adding.getByTestId('write-mode').click()
  await page.getByRole('option', { name: 'Replace' }).click()

  const answered = page.waitForResponse('**/api/v1/locations')
  letGo()
  await (await answered).finished()
  await settled(page)

  await expect(to).toContainText('e2e-out')
  await expect(adding.getByTestId('write-mode')).toContainText('Replace')
})

test('New adds many links in one step, and closed before that, in any way, adds none', async ({ page, request }) => {
  const links = Array.from({ length: 60 }, (_, n) => `http://127.0.0.1:9/file-${n}.iso`)
  const added = async () => ((await (await request.get('/api/v1/jobs')).json()) as { reference: string }[]).map((job) => job.reference)
  // On their way until let go, as on a slow line
  let requests = 0
  let letGo = () => {}
  const going = new Promise<void>((resolve) => (letGo = resolve))
  await page.route('**/api/v1/jobs/batch', async (route) => {
    requests++
    await going
    await route.continue().catch(() => undefined)
  })
  // The browser cancels a request by itself a moment after New has closed, and one let go before that is still sent
  let cancelled = 0
  page.on('requestfailed', (failed) => {
    if (failed.url().endsWith('/api/v1/jobs/batch')) cancelled++
  })
  await page.goto('/transfers')
  const adding = newOf(page)
  const send = async (some: string[]) => {
    await pasteLinks(page, ...some)
    await sendTo(page, /e2e-out/)
    await adding.getByRole('button', { name: `Add ${some.length} transfers` }).click()
  }

  const ways = [
    () => adding.getByRole('button', { name: 'Cancel' }).click(),
    () => adding.getByRole('button', { name: 'Close' }).click(),
  ]
  for (const [i, close] of ways.entries()) {
    await send(links.slice(0, 3))
    await expect.poll(() => requests).toBe(i + 1)
    await close()
    await expect(adding).toHaveCount(0)
    await expect.poll(() => cancelled).toBe(i + 1)
  }
  letGo()
  await page.unrouteAll({ behavior: 'wait' })
  expect(await added()).toEqual([])

  // Opened again, it adds them all, in their order, though it shows only the first; they fail at once
  await pasteLinks(page, ...links)
  await expect(itemIn(page)).toHaveCount(50)
  await adding.getByRole('button', { name: 'Show all 60' }).click()
  await expect(itemIn(page)).toHaveCount(60)
  await sendTo(page, /e2e-out/)
  await adding.getByRole('button', { name: 'Add 60 transfers' }).click()
  await expect(adding).toHaveCount(0, { timeout: 15_000 })
  expect(await added()).toEqual(links)
})

test('transfers that fail are one notice, which counts them and keeps off New', async ({ page, request }) => {
  // Nothing listens there, so each fails once its tries are over
  const fail = async (from: number, count: number) => {
    const added = await request.post('/api/v1/jobs/batch', {
      data: Array.from({ length: count }, (_, n) => ({ reference: `http://127.0.0.1:9/file-${from + n}.iso`, destination: 'location://e2e-out/' })),
    })
    expect(added.ok()).toBeTruthy()
  }
  const failed = async () => ((await (await request.get('/api/v1/jobs')).json()) as { state: string }[]).filter(({ state }) => state === 'Failed').length
  // Not the copy their live region reads out
  const notice = page.locator('[data-slot="title"]', { hasText: /failed$/ })
  await page.goto('/transfers')
  await expect(page.getByText('No transfers yet')).toBeVisible()

  await fail(0, 12)
  await expect(notice).toHaveText(['12 transfers failed'], { timeout: 30_000 })
  await settled(page)
  await page.screenshot({ path: `${screenshots}/failed-notice.png` })

  // It goes while New is open, and those that fail meanwhile wait, so New's buttons can be pressed
  await page.getByTestId('new-transfer').click()
  const adding = newOf(page)
  await expect(adding).toBeVisible()
  await expect(notice).toHaveCount(0)
  await fail(12, 3)
  await expect.poll(failed, { timeout: 30_000 }).toBe(15)
  await pasteLinks(page, 'location://e2e-in/hello.bin')
  await expect(notice).toHaveCount(0)
  await adding.getByRole('button', { name: 'Add transfer' }).click()
  await expect(adding).toHaveCount(0)
  await expect(notice).toHaveText(['15 transfers failed'])

  // Dismissed, the next one starts anew
  await page.locator('li', { has: notice }).getByRole('button', { name: 'Close', includeHidden: true }).click()
  await expect(notice).toHaveCount(0)
  await fail(15, 1)
  await expect(notice).toHaveText(['file-15.iso failed'], { timeout: 30_000 })
  await page.locator('li', { has: notice }).getByRole('button', { name: 'Show' }).click()
  await expect(page).toHaveURL(/\/transfers\?group=attention$/)
  // They failed alike, so they're one row of the overview, which lists them, and each its own of their group's table
  await expect(page.locator('[data-job]')).toHaveCount(16)
  await page.getByTestId('groups').getByRole('link', { name: 'Overview' }).click()
  await expect(page.getByTestId('alike')).toContainText('16 transfers failed')
  await page.getByTestId('alike').getByRole('button', { name: 'Show the transfers' }).click()
  await expect(page.getByTestId('alike').locator('[data-job]')).toHaveCount(16)
})

test('New saves into a folder of a location, typed, found or a new one, and offers it again', async ({ page, request }) => {
  const destinations = async () => ((await (await request.get('/api/v1/jobs')).json()) as { destination: string }[]).map((job) => job.destination)
  await page.goto('/transfers')
  const adding = newOf(page)
  await pasteLinks(page, 'location://e2e-in/hello.bin')
  await sendTo(page, /e2e-out/)

  // A folder that isn't there yet, inside another, is only named
  await adding.getByRole('button', { name: 'Choose a folder' }).click()
  const finder = page.getByRole('dialog', { name: 'Choose a folder in e2e-out' })
  await finder.getByLabel('New folder').fill('films')
  await finder.getByRole('button', { name: 'Add folder' }).click()
  await expect(finder.getByTestId('location-browser')).toContainText('New folder. Created when the first file is saved.')
  await finder.getByLabel('New folder').fill('My 2026')
  await settled(page)
  await page.screenshot({ path: `${screenshots}/folder-dialog.png` })
  await finder.getByRole('button', { name: 'Use this folder' }).click()
  const folder = adding.getByRole('textbox', { name: 'Folder' })
  await expect(folder).toHaveValue('films/My 2026')
  await expect(adding.getByRole('combobox', { name: 'To', exact: true })).toContainText('e2e-out')
  await settled(page)
  await page.screenshot({ path: `${screenshots}/new-folder.png` })
  await adding.getByRole('button', { name: 'Add transfer' }).click()
  await expect(adding).toHaveCount(0)
  expect(await destinations()).toEqual(['location://e2e-out/films/My%202026/'])
  await expect(page.locator('[data-job]')).toHaveAttribute('data-state', 'Completed', { timeout: 15_000 })
  const saved = (await (await request.get('/api/v1/locations/e2e-out/items?path=films%2FMy%202026')).json()) as { name: string }[]
  expect(saved.map((item) => item.name)).toContain('hello.bin')

  // There now, it's found by opening folders, and among those used before
  await page.getByTestId('new-transfer').click()
  await sendTo(page, /e2e-out/)
  await adding.getByRole('button', { name: 'Choose a folder' }).click()
  await expect(finder.getByRole('group', { name: 'Recent' }).getByRole('button')).toHaveText(['films/My 2026'])
  await finder.getByTestId('location-browser').getByRole('button', { name: 'films', exact: true }).click()
  await expect(finder.locator('[data-item="films/My 2026"]')).toBeVisible()
  await finder.getByRole('button', { name: 'Use this folder' }).click()
  await expect(folder).toHaveValue('films')

  // Typed, it never leads out of the location
  await folder.fill('../ films / music ')
  await folder.blur()
  await expect(folder).toHaveValue('films/music')
  await pasteLinks(page, 'location://e2e-in/hello.bin')
  await adding.getByRole('button', { name: 'Add transfer' }).click()
  await expect(adding).toHaveCount(0)
  expect(await destinations()).toContain('location://e2e-out/films/music/')
})

test('New says what a transfer does with a file that is there, from the setting unless chosen, which its details show', async ({ page, request }) => {
  // hello.bin is in e2e-out, whatever ran before
  const first = await request.post('/api/v1/jobs', { data: { reference: 'location://e2e-in/hello.bin', destination: 'location://e2e-out/', writeMode: 'Overwrite' } })
  const firstId = ((await first.json()) as { id: string }).id
  await expect.poll(async () => ((await (await request.get(`/api/v1/jobs/${firstId}`)).json()) as { state: string }).state, { timeout: 15_000 }).toBe('Completed')
  const settings = (await (await request.get('/api/v1/settings')).json()) as { writeMode: string }
  expect(settings.writeMode).toBe('KeepBoth')

  await page.goto('/transfers')
  await page.getByTestId('new-transfer').click()
  const adding = newOf(page)
  const mode = adding.getByRole('combobox', { name: 'If the file exists' })
  await expect(mode).toContainText('Keep both')
  await expect(adding).toContainText('The new file gets a number in its name')
  await pasteLinks(page, 'location://e2e-in/hello.bin')
  await sendTo(page, /e2e-out/)
  await mode.click()
  await page.getByRole('option', { name: 'Fail the transfer' }).click()
  await expect(adding).toContainText('The existing file is kept, and the transfer fails.')
  await settled(page)
  await page.screenshot({ path: `${screenshots}/new-write-mode.png` })
  await adding.getByRole('button', { name: 'Add transfer' }).click()
  await expect(adding).toHaveCount(0)

  const jobs = (await (await request.get('/api/v1/jobs')).json()) as { id: string; writeMode: string }[]
  const failing = jobs.find((job) => job.id !== firstId)!
  expect(failing.writeMode).toBe('Fail')
  const download = row(page, failing.id)
  await expect(page.getByTestId('group-attention').locator(download)).toBeVisible({ timeout: 15_000 })
  await download.getByRole('button', { name: 'hello.bin', exact: true }).click()
  await expect(page.getByTestId('details').getByTestId('write-mode')).toHaveText('Fail the transfer')
})

test('a download pauses, resumes, shows its details, takes labels and limits, and is removed with its files', async ({ page, request }) => {
  const id = await slowJob(request)
  await page.goto('/transfers')
  const download = row(page, id)
  await expect(page.getByTestId('group-in-progress').locator(download)).toHaveAttribute('data-state', 'Transferring', { timeout: 15_000 })
  await expect(download).toContainText('KB/s', { timeout: 15_000 })

  await download.getByRole('button', { name: 'Pause' }).click()
  await expect(page.getByTestId('group-queue').locator(download)).toContainText('Paused at')
  await download.getByRole('button', { name: 'Resume' }).click()
  await expect(page.getByTestId('group-in-progress').locator(download)).toHaveAttribute('data-state', 'Transferring')

  // The details, beside the list: its link, labels and limits, changed from here, each saved once there's something to save
  await download.getByRole('button', { name: 'hello.bin', exact: true }).click()
  const details = page.getByTestId('details')
  await expect(details).toBeVisible()
  await expect(details).toContainText('location://e2e-in/hello.bin')
  await expect(details.getByRole('link', { name: 'e2e-out' })).toHaveAttribute('href', '/locations/e2e-out')
  await expect(details.getByRole('button', { name: 'Save' })).toHaveCount(0)
  await expect(details.getByRole('button', { name: 'Apply limits' })).toHaveCount(0)
  // One another transfer has is found by typing a part of it, which doesn't become one itself
  const other = await request.post('/api/v1/jobs', { data: { reference: 'location://e2e-in/hello.bin', destination: 'location://e2e-out/', labels: ['known-elsewhere'] } })
  expect(other.ok()).toBe(true)
  await details.getByLabel('Labels').fill('elsew')
  await details.getByTestId('known-labels').getByRole('button', { name: 'known-elsewhere' }).click()
  await request.post('/api/v1/jobs/remove', { data: [((await other.json()) as { id: string }).id] })
  await details.getByLabel('Labels').fill('e2e-label')
  // Without Enter, too, as leaving the field adds what's typed
  await details.getByRole('button', { name: 'Save' }).click()
  await expect(page.getByText('Labels saved', { exact: true })).toBeVisible()
  await details.getByRole('spinbutton').first().fill('100')
  await details.getByRole('button', { name: 'Apply limits' }).click()
  await expect(page.getByText('Limits changed', { exact: true })).toBeVisible()
  await settled(page)
  await page.screenshot({ path: `${screenshots}/details.png` })
  const job = (await (await request.get(`/api/v1/jobs/${id}`)).json()) as { labels: string[]; limits: { maxBytesPerSecond: number } }
  expect(job.labels).toEqual(['known-elsewhere', 'e2e-label'])
  expect(job.limits.maxBytesPerSecond).toBe(100_000)
  await details.getByRole('button', { name: 'Close details' }).click()
  await expect(details).toHaveCount(0)

  // The page can then show only those with it, as its address says
  await page.getByTestId('label').click()
  await page.getByRole('option', { name: 'e2e-label' }).click()
  await expect(page).toHaveURL(/label=e2e-label/)
  await expect(download).toBeVisible()
  await settled(page)
  await page.screenshot({ path: `${screenshots}/filter-label.png` })
  await page.goto('/transfers?label=other')
  await expect(page.getByTestId('label')).toContainText('other')
  await expect(download).toHaveCount(0)
  await page.getByTestId('label').click()
  await page.getByRole('option', { name: 'All labels' }).click()

  // Where the details lie over the list, what asks before removing lies over them, and leaves them open when it's cancelled
  const wide = page.viewportSize()!
  await page.setViewportSize({ width: 375, height: 760 })
  await download.getByRole('button', { name: 'hello.bin', exact: true }).click()
  await details.getByRole('button', { name: 'Remove', exact: true }).click()
  await settled(page)
  await page.screenshot({ path: `${screenshots}/remove-phone.png` })
  await page.getByRole('dialog', { name: 'Remove hello.bin?' }).getByRole('button', { name: 'Cancel' }).click()
  await expect(page.getByRole('dialog', { name: 'Remove hello.bin?' })).toHaveCount(0)
  await details.getByRole('button', { name: 'Close details' }).click()
  await expect(details).toHaveCount(0)
  await page.setViewportSize(wide)

  // Removing with its files asks first
  await download.getByRole('button', { name: 'More for hello.bin' }).click()
  await page.getByRole('menuitem', { name: 'Remove and delete files' }).click()
  const confirm = page.getByRole('dialog', { name: 'Remove hello.bin?' })
  await expect(confirm.getByRole('checkbox', { name: /Also delete/ })).toBeChecked()
  await confirm.getByRole('button', { name: 'Remove and delete' }).click()
  await expect(download).toHaveCount(0)
  expect((await request.get(`/api/v1/jobs/${id}`)).status()).toBe(404)
})

test('New sends files picked in a location to another, and the page shows them by type and location', async ({ page }) => {
  await page.goto('/transfers')
  await expect(page.getByText('No transfers yet')).toBeVisible()
  const adding = newOf(page)
  await chooseFiles(page, 'e2e-in', 'hello.bin')
  await expect(itemIn(page)).toContainText('hello.bin')
  await expect(itemIn(page)).toContainText('Copy')
  await expect(itemIn(page)).toContainText('2.1 MB')
  await expect(adding.getByTestId('new-total')).toContainText('1 transfer, 2.1 MB')

  // A link to upload to is checked before anything is sent
  await sendTo(page, 'Upload link…')
  await adding.getByLabel('Link', { exact: true }).fill('dav.example.test')
  await adding.getByRole('button', { name: 'Add transfer' }).click()
  await expect(adding.getByText('“dav.example.test” isn\'t a valid link.')).toBeVisible()
  await sendTo(page, /e2e-out/)
  // What's in a location can be moved instead, to another only
  const ways = adding.getByTestId('copy-or-move')
  await ways.getByRole('tab', { name: 'Move' }).click()
  await expect(ways).toContainText('Each original is deleted after its copy is verified.')
  await expect(itemIn(page)).toContainText('Move')
  await settled(page)
  await page.screenshot({ path: `${screenshots}/new-transfer-files.png` })
  await ways.getByRole('tab', { name: 'Copy' }).click()
  await adding.getByRole('button', { name: 'Add transfer' }).click()
  await expect(page.getByText('Added a transfer', { exact: true })).toBeVisible()
  await expect(adding).toHaveCount(0)

  const copy = page.locator('[data-type="copy"]')
  await expect(copy).toHaveAttribute('data-state', 'Completed', { timeout: 15_000 })
  await expect(copy.getByRole('img', { name: 'Copy' })).toBeVisible()

  // Filtered by type and location, in the address too
  const type = page.getByTestId('type')
  await expect(type).toContainText('All types')
  await type.click()
  await expect(page.getByRole('option')).toHaveText(['All types', 'Download', 'Upload', 'Copy', 'Move'])
  await page.getByRole('option', { name: 'Download' }).click()
  await expect(page.getByText('No matching transfers')).toBeVisible()
  await type.click()
  await page.getByRole('option', { name: 'Copy' }).click()
  await expect(copy).toBeVisible()
  await page.getByTestId('location').click()
  await page.getByRole('option', { name: 'e2e-out' }).click()
  await expect(copy).toBeVisible()
  await expect(page).toHaveURL(/type=copy&location=e2e-out/)
  await settled(page)
  await page.screenshot({ path: `${screenshots}/transfers-filtered.png` })
  await page.getByTestId('location').click()
  await page.getByRole('option', { name: 'downloads', exact: true }).click()
  await expect(page.getByText('No matching transfers')).toBeVisible()
  await page.getByRole('button', { name: 'Clear filters' }).click()
  await expect(copy).toBeVisible()
})

test('New adds links and files in one go, and says of each whether it is a download, an upload or a copy', async ({ page }) => {
  // Taken here, as neither the site nor where to upload to is there
  const added = await takeAdded(page)
  await page.goto('/transfers')
  const adding = newOf(page)
  await pasteLinks(page, 'https://example.test/file.iso')
  await chooseFiles(page, 'e2e-in', 'hello.bin')
  await sendTo(page, /e2e-out/)
  const link = itemIn(page, 'https://example.test/file.iso')
  const file = itemIn(page, 'location://e2e-in/hello.bin')
  await expect(link).toContainText('Download')
  await expect(file).toContainText('Copy')
  await expect(adding.getByTestId('new-total')).toHaveText('2 transfers')

  // To a server, the file is an upload
  await sendTo(page, 'Upload link…')
  await adding.getByLabel('Link', { exact: true }).fill('https://dav.example.test/files/')
  await expect(file).toContainText('Upload')
  await settled(page)
  await page.screenshot({ path: `${screenshots}/new-links-and-files.png` })

  await sendTo(page, /e2e-out/)
  await adding.getByRole('button', { name: 'Add 2 transfers' }).click()
  await expect(page.getByText('Added 2 transfers', { exact: true })).toBeVisible()
  expect(added).toEqual([
    { reference: 'https://example.test/file.iso', destination: 'location://e2e-out/', writeMode: 'KeepBoth' },
    { reference: 'location://e2e-in/hello.bin', destination: 'location://e2e-out/', writeMode: 'KeepBoth', resolver: 'naqel' },
  ])
})

test('a folder chosen in New goes into one of its name', async ({ page, request }) => {
  // One made by a transfer into it, beside a file that isn't in it
  const made = await request.post('/api/v1/jobs', { data: { reference: 'location://e2e-in/hello.bin', destination: 'location://e2e-out/boxed/', writeMode: 'Overwrite' } })
  const { id } = (await made.json()) as { id: string }
  await expect.poll(async () => ((await (await request.get(`/api/v1/jobs/${id}`)).json()) as { state: string }).state, { timeout: 15_000 }).toBe('Completed')

  await page.goto('/transfers')
  await chooseFiles(page, 'e2e-out', 'boxed')
  await expect(itemIn(page)).toContainText('boxed')
  await sendTo(page, /downloads/)
  await newOf(page).getByRole('button', { name: 'Add transfer' }).click()
  await expect(newOf(page)).toHaveCount(0)
  const jobs = (await (await request.get('/api/v1/jobs')).json()) as { id: string; destination: string }[]
  const copy = jobs.find((job) => job.id !== id)!
  expect(copy.destination).toBe('location://downloads/boxed/')
  await expect(row(page, copy.id)).toHaveAttribute('data-state', 'Completed', { timeout: 15_000 })
  const saved = (await (await request.get('/api/v1/locations/downloads/items?path=boxed')).json()) as { name: string }[]
  expect(saved.map((item) => item.name)).toContain('hello.bin')
})

test("what's in New stays while another page is open, until it's closed", async ({ page }) => {
  await page.goto('/transfers')
  await pasteLinks(page, 'location://e2e-in/hello.bin')
  await sendTo(page, /e2e-out/)
  const sections = page.getByRole('navigation', { name: 'Sections' })
  await sections.getByRole('link', { name: 'Settings' }).click()
  await expect(newOf(page)).toHaveCount(0)
  await sections.getByRole('link', { name: /^Transfers/ }).click()
  await expect.poll(itemsIn(page)).toEqual(['location://e2e-in/hello.bin'])
  await expect(newOf(page).getByRole('combobox', { name: 'To', exact: true })).toContainText('e2e-out')

  await newOf(page).getByRole('button', { name: 'Cancel' }).click()
  await page.getByTestId('new-transfer').click()
  await expect(newOf(page)).toContainText('Paste links, drop files and folders here')
  await expect(newOf(page).getByRole('combobox', { name: 'To', exact: true })).toContainText('downloads')
})

test('all in progress are paused together, and all completed go from the list', async ({ page, request }) => {
  const ids = [await slowJob(request), await slowJob(request)]
  await page.goto('/transfers')
  const running = page.getByTestId('group-in-progress')
  await expect(running.locator('[data-job]')).toHaveCount(2, { timeout: 15_000 })
  await running.getByRole('button', { name: 'Pause all' }).click()
  const queue = page.getByTestId('group-queue')
  for (const id of ids) await expect(queue.locator(`[data-job="${id}"]`)).toHaveAttribute('data-state', 'Paused')
  await expect(running).toHaveCount(0)

  // Resumed together, without the limit they're soon over
  for (const id of ids) await request.put(`/api/v1/jobs/${id}/limits`, { data: { maxBytesPerSecond: 0, maxConnections: null } })
  await queue.getByRole('button', { name: 'Resume all' }).click()
  const completed = page.getByTestId('group-completed')
  await expect(completed.locator('[data-job]')).toHaveCount(2, { timeout: 15_000 })

  await completed.getByRole('button', { name: 'Remove all from list' }).click()
  await page.getByRole('dialog', { name: 'Remove 2 transfers?' }).getByRole('button', { name: 'Remove', exact: true }).click()
  await expect(page.getByText('No transfers yet')).toBeVisible()
})

test('the page searches and sorts, and changes the speed limit of all', async ({ page, request }) => {
  const first = await slowJob(request)
  const second = await slowJob(request)
  for (const id of [first, second]) await request.post(`/api/v1/jobs/${id}/pause`)
  const third = await slowJob(request)
  await page.goto('/transfers')
  const queue = page.getByTestId('group-queue').locator('[data-job]')
  await expect(queue).toHaveCount(2)

  // The next to start is the queue's first by default; another order is kept once chosen
  await expect(queue.first()).toHaveAttribute('data-job', first)
  await page.getByRole('combobox', { name: 'Sort' }).click()
  await page.getByRole('option', { name: 'Newest first' }).click()
  await expect(queue.first()).toHaveAttribute('data-job', second)
  await page.reload()
  await expect(queue.first()).toHaveAttribute('data-job', second)

  await page.getByLabel('Filter by name').fill('nothing like it')
  await expect(page.getByText('No matching transfers')).toBeVisible()
  await page.getByLabel('Filter by name').fill('hello')
  await expect(page.locator('[data-job]')).toHaveCount(3)

  // The limit of all of them together, at once
  await expect(row(page, third)).toHaveAttribute('data-state', 'Transferring', { timeout: 15_000 })
  await page.getByTestId('speed-limit').click()
  await page.getByRole('menuitemcheckbox', { name: '5 MB/s', exact: true }).click()
  await expect(page.getByTestId('speed-limit')).toContainText('5 MB/s')
  const limit = async () => ((await (await request.get('/api/v1/settings')).json()) as { maxBytesPerSecond: number }).maxBytesPerSecond
  expect(await limit()).toBe(5_000_000)
  await page.getByTestId('speed-limit').click()
  await page.getByRole('menuitemcheckbox', { name: 'Unlimited' }).click()
  await expect.poll(limit).toBe(0)
})

test("a plugin's prompts open, and are responded to or declined", async ({ page }) => {
  const field = (key: string, title: string, kind: string, more: object = {}) => ({
    key, title, kind, description: null, default: null, choices: [], choiceTitles: {}, choiceFacts: {}, multiple: false, visibleWhen: null, required: true, multiline: false, group: null, ...more,
  })
  const picture = 'iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg=='
  const asked = new Date().toISOString()
  const prompts = [
    {
      id: 'q1',
      asked,
      pluginId: null,
      request: {
        key: 'prompts.password',
        title: 'This link needs a password',
        arguments: {},
        jobId: null,
        view: {
          title: 'secret.bin',
          image: '',
          imageType: null,
          facts: [],
          refreshOn: [],
          blocks: [
            { type: 'text', text: 'The file is protected.', key: null, arguments: {} },
            { type: 'fields', fields: [field('password', 'Password', 'Secret')] },
            { type: 'actions', actions: [{ key: 'open', title: 'Open', kind: 'Primary', url: null }] },
          ],
        },
      },
    },
    {
      id: 'q2',
      asked,
      pluginId: null,
      request: {
        key: 'prompts.quality',
        title: 'Which quality?',
        arguments: {},
        jobId: null,
        view: {
          title: 'A clip',
          image: picture,
          imageType: 'image/png',
          facts: [],
          refreshOn: [],
          blocks: [
            { type: 'fields', fields: [field('quality', 'Quality', 'Choice', { choices: ['1080p', '720p'], default: '1080p' })] },
            { type: 'actions', actions: [{ key: 'download', title: 'Download', kind: 'Primary', url: null }] },
          ],
        },
      },
    },
  ]
  const responses: { id: string; body: unknown }[] = []
  await page.route('**/api/v1/prompts', (route) => route.fulfill({ json: prompts }))
  await page.route('**/api/v1/prompts/*/response', async (route) => {
    responses.push({ id: route.request().url().split('/').at(-2)!, body: route.request().postDataJSON() })
    await route.fulfill({ status: 204 })
  })
  await page.goto('/transfers')

  // A prompt is its view: what it's about, its text and fields, and its buttons the responses, after Later and Decline
  const secret = page.getByRole('dialog', { name: 'This link needs a password' })
  await expect(secret).toBeVisible()
  await expect(secret).toContainText('secret.bin')
  await expect(secret).toContainText('The file is protected.')
  // A button responds only once its fields are right
  await secret.getByRole('button', { name: 'Open' }).click()
  await expect(secret).toContainText('Enter a value.')
  expect(responses).toEqual([])
  await secret.getByRole('textbox', { name: 'Password' }).fill('open sesame')
  await settled(page)
  await page.screenshot({ path: `${screenshots}/prompt.png` })
  // Enter presses the primary button
  await secret.getByRole('textbox', { name: 'Password' }).press('Enter')

  const choice = page.getByRole('dialog', { name: 'Which quality?' })
  await expect(choice).toBeVisible()
  await expect(choice.locator('img')).toBeVisible()
  await expect(choice).toContainText('A clip')
  await expect(choice.getByRole('combobox')).toContainText('1080p')
  await settled(page)
  await page.screenshot({ path: `${screenshots}/prompt-view.png` })
  await choice.getByRole('button', { name: 'Decline' }).click()
  await expect(choice).toHaveCount(0)

  expect(responses).toEqual([
    { id: 'q1', body: { action: 'open', values: { password: 'open sesame' } } },
    { id: 'q2', body: { action: null, values: {} } },
  ])
})
