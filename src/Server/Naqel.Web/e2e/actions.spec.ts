import { expect, test, type APIRequestContext, type Page } from '@playwright/test'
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

test('New adds links to a location, and keeps those it could not add with why', async ({ page, request }) => {
  await page.goto('/transfers')
  await expect(page.getByText('No transfers yet')).toBeVisible()

  // N opens it, as the button does
  await page.keyboard.press('n')
  const dialog = page.getByRole('dialog', { name: 'New transfer' })
  await expect(dialog).toBeVisible()
  await dialog.getByLabel('Links').fill('location://e2e-in/hello.bin\nnothing://handles/this')
  await dialog.getByRole('combobox', { name: 'Save to' }).click()
  await page.getByRole('option', { name: /e2e-out/ }).click()
  await settled(page)
  await page.screenshot({ path: `${screenshots}/new-download.png` })
  await dialog.getByRole('button', { name: 'Add 2 downloads' }).click()

  await expect(page.getByText('Added a download', { exact: true })).toBeVisible()
  await expect(dialog.getByText(/nothing:\/\/handles\/this/).last()).toBeVisible()
  await expect(dialog.getByLabel('Links')).toHaveValue('nothing://handles/this')
  await dialog.getByRole('button', { name: 'Cancel' }).click()

  const jobs = (await (await request.get('/api/v1/jobs')).json()) as { id: string; destination: string }[]
  expect(jobs).toHaveLength(1)
  expect(jobs[0]!.destination).toBe('location://e2e-out/')
  await expect(row(page, jobs[0]!.id).getByText('Completed', { exact: true })).toBeVisible({ timeout: 15_000 })

  // Pasting one link in the bar opens the dialog with it
  await page.getByLabel('Paste a link to download').fill('location://e2e-in/hello.bin')
  await page.getByLabel('Paste a link to download').press('Enter')
  await expect(dialog.getByLabel('Links')).toHaveValue('location://e2e-in/hello.bin')
})

test("New says in the UI's language that Naqel can't be reached, and adds the links once it can", async ({ page }) => {
  await page.goto('/transfers')
  await expect(page.getByText('No transfers yet')).toBeVisible()
  await page.keyboard.press('n')
  const dialog = page.getByRole('dialog', { name: 'New transfer' })
  await dialog.getByLabel('Links').fill('location://e2e-in/hello.bin')
  await page.route('**/api/v1/jobs/batch', (route) => route.abort('connectionrefused'))
  await dialog.getByRole('button', { name: 'Add download' }).click()

  // Not the browser's own "Failed to fetch"
  await expect(dialog.getByText("Can't reach Naqel. Check the connection, then try again.")).toBeVisible()
  await expect(dialog.getByLabel('Links')).toHaveValue('location://e2e-in/hello.bin')

  await page.unroute('**/api/v1/jobs/batch')
  await dialog.getByRole('button', { name: 'Add download' }).click()
  await expect(dialog).toBeHidden()
  await expect(page.locator('[data-job]')).toHaveCount(1)
})

test('New keeps where to save that was chosen while it was still loading', async ({ page }) => {
  await page.goto('/transfers')
  await expect(page.getByText('No transfers yet')).toBeVisible()
  // The locations are listed anew as it opens, on a slow line
  let letGo = () => {}
  const going = new Promise<void>((resolve) => (letGo = resolve))
  await page.route('**/api/v1/locations', async (route) => {
    await going
    await route.continue()
  })
  await page.getByRole('button', { name: /^New\b/ }).click()
  const dialog = page.getByRole('dialog', { name: 'New transfer' })
  const saveTo = dialog.getByRole('combobox', { name: 'Save to' })
  await saveTo.click()
  await page.getByRole('option', { name: /e2e-out/ }).click()
  await expect(saveTo).toContainText('e2e-out')
  await dialog.getByTestId('write-mode').click()
  await page.getByRole('option', { name: 'Replace' }).click()

  const answered = page.waitForResponse('**/api/v1/locations')
  letGo()
  await (await answered).finished()
  await settled(page)

  await expect(saveTo).toContainText('e2e-out')
  await expect(dialog.getByTestId('write-mode')).toContainText('Replace')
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
  await page.goto('/transfers')
  const dialog = page.getByRole('dialog', { name: 'New transfer' })
  const send = async (some: string[]) => {
    await page.getByRole('button', { name: /^New\b/ }).click()
    await dialog.getByLabel('Links').fill(some.join('\n'))
    await dialog.getByRole('combobox', { name: 'Save to' }).click()
    await page.getByRole('option', { name: /e2e-out/ }).click()
    await dialog.getByRole('button', { name: `Add ${some.length} downloads` }).click()
  }

  const ways = [
    () => dialog.getByRole('button', { name: 'Cancel' }).click(),
    () => page.keyboard.press('Escape'),
    () => dialog.getByRole('button', { name: 'Close' }).click(),
  ]
  for (const [i, close] of ways.entries()) {
    await send(links.slice(0, 3))
    await expect.poll(() => requests).toBe(i + 1)
    await close()
    await expect(dialog).toHaveCount(0)
  }
  letGo()
  await page.unrouteAll({ behavior: 'wait' })
  expect(await added()).toEqual([])

  // Opened again, it adds them all, in their order; they fail at once
  await send(links)
  await expect(dialog).toHaveCount(0, { timeout: 15_000 })
  expect(await added()).toEqual(links)
})

test('transfers that fail are one notice, which counts them and keeps off an open dialog', async ({ page, request }) => {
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
  await page.getByRole('button', { name: /^New\b/ }).click()
  const dialog = page.getByRole('dialog', { name: 'New transfer' })
  await expect(dialog).toBeVisible()
  await expect(notice).toHaveCount(0)
  await fail(12, 3)
  await expect.poll(failed, { timeout: 30_000 }).toBe(15)
  await dialog.getByLabel('Links').fill('location://e2e-in/hello.bin')
  await expect(notice).toHaveCount(0)
  await dialog.getByRole('button', { name: 'Add download' }).click()
  await expect(dialog).toHaveCount(0)
  await expect(notice).toHaveText(['15 transfers failed'])

  // Dismissed, the next one starts anew
  await page.locator('li', { has: notice }).getByRole('button', { name: 'Close', includeHidden: true }).click()
  await expect(notice).toHaveCount(0)
  await fail(15, 1)
  await expect(notice).toHaveText(['file-15.iso failed'], { timeout: 30_000 })
  await page.locator('li', { has: notice }).getByRole('button', { name: 'Show' }).click()
  await expect(page).toHaveURL(/\/transfers\?state=failed$/)
})

test('New saves into a folder of a location, typed, found or a new one, and offers it again', async ({ page, request }) => {
  const destinations = async () => ((await (await request.get('/api/v1/jobs')).json()) as { destination: string }[]).map((job) => job.destination)
  await page.goto('/transfers')
  await page.getByRole('button', { name: /^New\b/ }).click()
  const dialog = page.getByRole('dialog', { name: 'New transfer' })
  await dialog.getByLabel('Links').fill('location://e2e-in/hello.bin')
  await dialog.getByRole('combobox', { name: 'Save to' }).click()
  await page.getByRole('option', { name: /e2e-out/ }).click()

  // A folder that isn't there yet, inside another, is only named
  await dialog.getByRole('button', { name: 'Choose a folder' }).click()
  const finder = page.getByRole('dialog', { name: 'Choose a folder in e2e-out' })
  await finder.getByLabel('New folder').fill('films')
  await finder.getByRole('button', { name: 'Add folder' }).click()
  await expect(finder.getByTestId('location-browser')).toContainText("A new folder. It's created when something is saved in it.")
  await finder.getByLabel('New folder').fill('My 2026')
  await settled(page)
  await page.screenshot({ path: `${screenshots}/folder-dialog.png` })
  await finder.getByRole('button', { name: 'Use this folder' }).click()
  const folder = dialog.getByRole('textbox', { name: 'Folder' })
  await expect(folder).toHaveValue('films/My 2026')
  await expect(dialog.getByRole('combobox', { name: 'Save to' })).toContainText('e2e-out')
  await settled(page)
  await page.screenshot({ path: `${screenshots}/new-folder.png` })
  await dialog.getByRole('button', { name: 'Add download' }).click()
  await expect(dialog).toHaveCount(0)
  expect(await destinations()).toEqual(['location://e2e-out/films/My%202026/'])
  await expect(page.locator('[data-job]').getByText('Completed', { exact: true })).toBeVisible({ timeout: 15_000 })
  const saved = (await (await request.get('/api/v1/locations/e2e-out/items?path=films%2FMy%202026')).json()) as { name: string }[]
  expect(saved.map((item) => item.name)).toContain('hello.bin')

  // There now, it's found by opening folders, and among those used before
  await page.getByRole('button', { name: /^New\b/ }).click()
  await dialog.getByRole('combobox', { name: 'Save to' }).click()
  await page.getByRole('option', { name: /e2e-out/ }).click()
  await dialog.getByRole('button', { name: 'Choose a folder' }).click()
  await expect(finder.getByRole('group', { name: 'Used before' }).getByRole('button')).toHaveText(['films/My 2026'])
  await finder.getByTestId('location-browser').getByRole('button', { name: 'films', exact: true }).click()
  await expect(finder.locator('[data-item="films/My 2026"]')).toBeVisible()
  await finder.getByRole('button', { name: 'Use this folder' }).click()
  await expect(folder).toHaveValue('films')

  // Typed, it never leads out of the location
  await folder.fill('../ films / music ')
  await folder.blur()
  await expect(folder).toHaveValue('films/music')
  await dialog.getByLabel('Links').fill('location://e2e-in/hello.bin')
  await dialog.getByRole('button', { name: 'Add download' }).click()
  await expect(dialog).toHaveCount(0)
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
  await page.getByRole('button', { name: /^New\b/ }).click()
  const dialog = page.getByRole('dialog', { name: 'New transfer' })
  const mode = dialog.getByRole('combobox', { name: 'If the file exists' })
  await expect(mode).toContainText('Keep both')
  await expect(dialog).toContainText('The new file gets a number in its name')
  await dialog.getByLabel('Links').fill('location://e2e-in/hello.bin')
  await dialog.getByRole('combobox', { name: 'Save to' }).click()
  await page.getByRole('option', { name: /e2e-out/ }).click()
  await mode.click()
  await page.getByRole('option', { name: 'Fail the transfer' }).click()
  await expect(dialog).toContainText('The existing file is kept, and the transfer fails.')
  await settled(page)
  await page.screenshot({ path: `${screenshots}/new-write-mode.png` })
  await dialog.getByRole('button', { name: 'Add download' }).click()
  await expect(dialog).toHaveCount(0)

  const jobs = (await (await request.get('/api/v1/jobs')).json()) as { id: string; writeMode: string }[]
  const failing = jobs.find((job) => job.id !== firstId)!
  expect(failing.writeMode).toBe('Fail')
  const download = row(page, failing.id)
  await expect(download.getByText('Failed', { exact: true })).toBeVisible({ timeout: 15_000 })
  await download.getByRole('button', { name: 'hello.bin', exact: true }).click()
  await expect(page.getByTestId('details').getByTestId('write-mode')).toHaveText('Fail the transfer')
})

test('a download pauses, resumes, shows its details, takes labels and limits, and is removed with its files', async ({ page, request }) => {
  const id = await slowJob(request)
  await page.goto('/transfers')
  const download = row(page, id)
  await expect(download.getByText('Transferring')).toBeVisible({ timeout: 15_000 })

  await download.getByRole('button', { name: 'Pause' }).click()
  await expect(download.getByText('Paused', { exact: true })).toBeVisible()
  await expect(download).toContainText('Paused at')
  await download.getByRole('button', { name: 'Resume' }).click()
  await expect(download.getByText('Transferring')).toBeVisible()

  // The details: its link, labels and limits, changed from here
  await download.getByRole('button', { name: 'hello.bin', exact: true }).click()
  const details = page.getByTestId('details')
  await expect(details).toBeVisible()
  await expect(details).toContainText('location://e2e-in/hello.bin')
  await expect(details).toContainText('location://e2e-out/')
  await details.getByLabel('Labels').fill('e2e-label')
  await details.getByLabel('Labels').press('Enter')
  await details.getByRole('button', { name: 'Save' }).click()
  await expect(page.getByText('Labels saved', { exact: true })).toBeVisible()
  await details.getByRole('spinbutton').first().fill('100')
  await details.getByRole('button', { name: 'Apply limits' }).click()
  await expect(page.getByText('Limits changed', { exact: true })).toBeVisible()
  await settled(page)
  await page.screenshot({ path: `${screenshots}/details.png` })
  const job = (await (await request.get(`/api/v1/jobs/${id}`)).json()) as { labels: string[]; limits: { maxBytesPerSecond: number } }
  expect(job.labels).toEqual(['e2e-label'])
  expect(job.limits.maxBytesPerSecond).toBe(100_000)
  await page.keyboard.press('Escape')

  // Removing with its files asks first
  await download.getByRole('button', { name: 'More for hello.bin' }).click()
  await page.getByRole('menuitem', { name: 'Remove and delete files' }).click()
  const confirm = page.getByRole('dialog', { name: 'Remove hello.bin?' })
  await expect(confirm.getByRole('checkbox', { name: /Also delete/ })).toBeChecked()
  await confirm.getByRole('button', { name: 'Remove and delete' }).click()
  await expect(download).toHaveCount(0)
  expect((await request.get(`/api/v1/jobs/${id}`)).status()).toBe(404)
})

test('New sends files picked in a location to another, and the list shows them by way and location', async ({ page }) => {
  await page.goto('/transfers')
  await expect(page.getByText('No transfers yet')).toBeVisible()
  await page.getByRole('button', { name: /^New\b/ }).click()
  const dialog = page.getByRole('dialog', { name: 'New transfer' })
  await dialog.getByRole('tab', { name: 'Files' }).click()
  await dialog.getByRole('combobox', { name: 'From' }).click()
  await page.getByRole('option', { name: 'e2e-in' }).click()
  const browser = dialog.getByTestId('location-browser')
  await expect(browser.locator('[data-item="hello.bin"]')).toContainText('2.1 MB')
  await browser.getByRole('checkbox', { name: 'Choose hello.bin' }).check()
  await expect(dialog.getByLabel('Selected')).toContainText('hello.bin')

  // A link to upload to is checked before anything is sent
  await dialog.getByRole('combobox', { name: 'To' }).click()
  await page.getByRole('option', { name: 'Upload link…' }).click()
  await dialog.getByLabel('Link').fill('dav.example.test')
  await dialog.getByRole('button', { name: 'Add transfer' }).click()
  await expect(dialog.getByText('“dav.example.test” isn\'t a valid link.')).toBeVisible()
  await dialog.getByRole('combobox', { name: 'To' }).click()
  await page.getByRole('option', { name: /e2e-out/ }).click()
  await settled(page)
  await page.screenshot({ path: `${screenshots}/new-transfer-files.png` })
  await dialog.getByRole('button', { name: 'Add transfer' }).click()
  await expect(page.getByText('Added a transfer', { exact: true })).toBeVisible()
  await expect(dialog).toHaveCount(0)

  const copy = page.locator('[data-direction="copy"]')
  await expect(copy.getByText('Completed', { exact: true })).toBeVisible({ timeout: 15_000 })
  await expect(copy.getByRole('img', { name: 'Copy' })).toBeVisible()

  // Filtered by type, in segments, and location, in the address too
  const types = page.getByTestId('direction')
  await expect(types.getByRole('tab')).toHaveText(['All', 'Downloads', 'Uploads', 'Copies'])
  await expect(types.getByRole('tab', { name: 'All' })).toHaveAttribute('aria-selected', 'true')
  await types.getByRole('tab', { name: 'Downloads' }).click()
  await expect(page.getByText('No matching transfers')).toBeVisible()
  await types.getByRole('tab', { name: 'Copies' }).click()
  await expect(copy).toBeVisible()
  await page.getByTestId('location').click()
  await page.getByRole('option', { name: 'e2e-out' }).click()
  await expect(copy).toBeVisible()
  await expect(page).toHaveURL(/direction=copy&location=e2e-out/)
  await settled(page)
  await page.screenshot({ path: `${screenshots}/transfers-filtered.png` })
  await page.getByTestId('location').click()
  await page.getByRole('option', { name: 'downloads', exact: true }).click()
  await expect(page.getByText('No matching transfers')).toBeVisible()
  await page.getByRole('button', { name: 'Clear filters' }).click()
  await expect(copy).toBeVisible()
})

test('several downloads are selected, paused and removed together', async ({ page, request }) => {
  const ids = [await slowJob(request), await slowJob(request)]
  await page.goto('/transfers')
  for (const id of ids) await expect(row(page, id).getByText(/Transferring|Queued|Preparing/)).toBeVisible({ timeout: 15_000 })

  await page.getByRole('checkbox', { name: 'Select all' }).click()
  await expect(page.getByText('2 selected')).toBeVisible()
  await settled(page)
  await page.screenshot({ path: `${screenshots}/selection.png` })
  const toolbar = page.getByRole('toolbar', { name: 'Selected transfers' })
  await toolbar.getByRole('button', { name: 'Pause', exact: true }).click()
  for (const id of ids) await expect(row(page, id).getByText('Paused', { exact: true })).toBeVisible()

  await toolbar.getByRole('button', { name: 'Remove', exact: true }).click()
  await page.getByRole('dialog', { name: 'Remove 2 transfers?' }).getByRole('button', { name: 'Remove', exact: true }).click()
  for (const id of ids) await expect(row(page, id)).toHaveCount(0)
})

test('the toolbar searches, sorts and changes the density', async ({ page, request }) => {
  const first = await slowJob(request)
  const second = await slowJob(request)
  await request.post(`/api/v1/jobs/${second}/pause`)
  await page.goto('/transfers')
  await expect(page.locator('[data-job]')).toHaveCount(2)

  // Newest first by default
  await expect(page.locator('[data-job]').first()).toHaveAttribute('data-job', second)
  await page.getByRole('combobox', { name: 'Sort' }).click()
  await page.getByRole('option', { name: 'Oldest first' }).click()
  await expect(page.locator('[data-job]').first()).toHaveAttribute('data-job', first)

  await page.getByLabel('Filter by name').fill('nothing like it')
  await expect(page.getByText('No matches')).toBeVisible()
  await page.getByLabel('Filter by name').fill('hello')
  await expect(page.locator('[data-job]')).toHaveCount(2)

  await page.getByRole('button', { name: 'Compact' }).click()
  await expect(page.locator('[data-job]').first()).toHaveClass(/row--compact/)
  await page.reload()
  await expect(page.locator('[data-job]').first()).toHaveClass(/row--compact/)
  await page.getByRole('button', { name: 'Comfortable' }).click()
})

test("a plugin's questions are asked, answered and declined", async ({ page }) => {
  const field = (key: string, title: string, kind: string, more: object = {}) => ({
    key, title, kind, description: null, default: null, choices: [], choiceTitles: {}, choiceFacts: {}, multiple: false, shownWhen: null, required: true, multiline: false, group: null, ...more,
  })
  const picture = 'iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg=='
  const asked = new Date().toISOString()
  const questions = [
    {
      id: 'q1',
      asked,
      pluginId: null,
      request: {
        key: 'questions.password',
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
        key: 'questions.quality',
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
  const answers: { id: string; body: unknown }[] = []
  await page.route('**/api/v1/interactions', (route) => route.fulfill({ json: questions }))
  await page.route('**/api/v1/interactions/*/answer', async (route) => {
    answers.push({ id: route.request().url().split('/').at(-2)!, body: route.request().postDataJSON() })
    await route.fulfill({ status: 204 })
  })
  await page.goto('/transfers')

  // A question is its view: what it's about, its text and fields, and its buttons the answers, after Later and Decline
  const secret = page.getByRole('dialog', { name: 'This link needs a password' })
  await expect(secret).toBeVisible()
  await expect(secret).toContainText('secret.bin')
  await expect(secret).toContainText('The file is protected.')
  // A button answers only once its fields are right
  await secret.getByRole('button', { name: 'Open' }).click()
  await expect(secret).toContainText('Enter a value.')
  expect(answers).toEqual([])
  await secret.getByRole('textbox', { name: 'Password' }).fill('open sesame')
  await settled(page)
  await page.screenshot({ path: `${screenshots}/question.png` })
  // Enter presses the primary button
  await secret.getByRole('textbox', { name: 'Password' }).press('Enter')

  const choice = page.getByRole('dialog', { name: 'Which quality?' })
  await expect(choice).toBeVisible()
  await expect(choice.locator('img')).toBeVisible()
  await expect(choice).toContainText('A clip')
  await expect(choice.getByRole('combobox')).toContainText('1080p')
  await settled(page)
  await page.screenshot({ path: `${screenshots}/question-view.png` })
  await choice.getByRole('button', { name: 'Decline' }).click()
  await expect(choice).toHaveCount(0)

  expect(answers).toEqual([
    { id: 'q1', body: { action: 'open', values: { password: 'open sesame' } } },
    { id: 'q2', body: { action: null, values: {} } },
  ])
})
