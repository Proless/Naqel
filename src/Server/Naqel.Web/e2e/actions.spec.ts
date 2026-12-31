import { expect, test, type APIRequestContext, type Page } from '@playwright/test'
import { chooseFiles, itemIn, itemsIn, newOf, pasteLinks, sendTo } from './new'
import { ensureLocations, screenshots, servers, settled } from './servers'

test.use({ baseURL: servers.actions })

/** A download that takes about 40 s, at 50 KB/s, so it can be paused and resumed while it runs */
async function slowTransfer(request: APIRequestContext, labels: string[] = []): Promise<string> {
  const added = await request.post('/api/v1/transfers', {
    data: { reference: 'location://e2e-in/hello.bin', destination: 'location://e2e-out/', limits: { maxBytesPerSecond: 50_000 }, labels },
  })
  expect(added.status()).toBe(201)
  return ((await added.json()) as { id: string }).id
}

async function removeAll(request: APIRequestContext): Promise<void> {
  for (const transfer of (await (await request.get('/api/v1/transfers')).json()) as { id: string }[]) {
    await request.delete(`/api/v1/transfers/${transfer.id}`)
  }
}

const row = (page: Page, id: string) => page.locator(`[data-transfer="${id}"]`)

test.beforeEach(async ({ request }) => {
  await ensureLocations(request)
  await removeAll(request)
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

  const transfers = (await (await request.get('/api/v1/transfers')).json()) as { id: string; destination: string }[]
  expect(transfers).toHaveLength(1)
  expect(transfers[0]!.destination).toBe('location://e2e-out/')
  await expect(row(page, transfers[0]!.id)).toHaveAttribute('data-state', 'Completed', { timeout: 15_000 })

  // A link pasted into the bar, or typed there, opens New with it
  await pasteLinks(page, 'location://e2e-in/hello.bin')
  await expect.poll(itemsIn(page)).toEqual(['location://e2e-in/hello.bin'])
  await adding.getByRole('button', { name: 'Close' }).click()
  await page.getByLabel('From').fill('location://e2e-in/hello.bin')
  await page.getByLabel('From').press('Enter')
  await expect.poll(itemsIn(page)).toEqual(['location://e2e-in/hello.bin'])
})

test('New saves into a folder of a location, typed, found or a new one, and offers it again', async ({ page, request }) => {
  const destinations = async () => ((await (await request.get('/api/v1/transfers')).json()) as { destination: string }[]).map((transfer) => transfer.destination)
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
  await expect(page.locator('[data-transfer]')).toHaveAttribute('data-state', 'Completed', { timeout: 15_000 })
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

test('a download pauses, resumes, shows its details, takes labels and limits, and is removed with its files', async ({ page, request }) => {
  const id = await slowTransfer(request)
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
  // One another transfer has is found by typing a part of it, which doesn't become one itself. That transfer is slow, as the
  // notice of one that completes lies over the details' buttons
  const other = await slowTransfer(request, ['known-elsewhere'])
  await details.getByLabel('Labels').fill('elsew')
  await details.getByTestId('known-labels').getByRole('button', { name: 'known-elsewhere' }).click()
  await request.post('/api/v1/transfers/remove', { data: [other] })
  await details.getByLabel('Labels').fill('e2e-label')
  // Without Enter, too, as leaving the field adds what's typed
  await details.getByRole('button', { name: 'Save' }).click()
  await expect(page.getByText('Labels saved', { exact: true })).toBeVisible()
  await details.getByRole('spinbutton').first().fill('100')
  await details.getByRole('button', { name: 'Apply limits' }).click()
  await expect(page.getByText('Limits changed', { exact: true })).toBeVisible()
  await settled(page)
  await page.screenshot({ path: `${screenshots}/details.png` })
  const transfer = (await (await request.get(`/api/v1/transfers/${id}`)).json()) as { labels: string[]; limits: { maxBytesPerSecond: number } }
  expect(transfer.labels).toEqual(['known-elsewhere', 'e2e-label'])
  expect(transfer.limits.maxBytesPerSecond).toBe(100_000)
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
  expect((await request.get(`/api/v1/transfers/${id}`)).status()).toBe(404)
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
  await sendTo(page, 'Link…')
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

test('the page searches and sorts, and changes the speed limit of all', async ({ page, request }) => {
  const first = await slowTransfer(request)
  const second = await slowTransfer(request)
  for (const id of [first, second]) await request.post(`/api/v1/transfers/${id}/pause`)
  const third = await slowTransfer(request)
  await page.goto('/transfers')
  const queue = page.getByTestId('group-queue').locator('[data-transfer]')
  await expect(queue).toHaveCount(2)

  // The next to start is the queue's first by default; another order is kept once chosen
  await expect(queue.first()).toHaveAttribute('data-transfer', first)
  await page.getByRole('combobox', { name: 'Sort' }).click()
  await page.getByRole('option', { name: 'Newest first' }).click()
  await expect(queue.first()).toHaveAttribute('data-transfer', second)
  await page.reload()
  await expect(queue.first()).toHaveAttribute('data-transfer', second)

  await page.getByLabel('Filter by name').fill('nothing like it')
  await expect(page.getByText('No matching transfers')).toBeVisible()
  await page.getByLabel('Filter by name').fill('hello')
  await expect(page.locator('[data-transfer]')).toHaveCount(3)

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
        transferId: null,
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
        transferId: null,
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
