import { expect, test, type Page } from '@playwright/test'
import { ensureLocations, screenshots, servers, settled } from './servers'

// On the server for the tests that change things, which puts back the locations the others need
test.use({ baseURL: servers.actions })

// A toast's title and description, not the copy their live region reads out
const toast = (page: Page, title: string) => page.locator('[data-slot="title"]', { hasText: title })
const toastDescription = (page: Page, text: string) => page.locator('[data-slot="description"]', { hasText: text })

test.beforeEach(async ({ request }) => {
  await ensureLocations(request)
  await request.delete('/api/v1/locations/films')
  await request.delete('/api/v1/locations/elsewhere')
})

test('a location is added, checked before it is sent, and removed after asking', async ({ page, request }) => {
  await page.goto('/locations')
  await expect(page.getByRole('heading', { name: 'Locations', level: 1 })).toBeVisible()
  const list = page.getByTestId('locations')
  await expect(list.locator('[data-location="e2e-in"]')).toContainText(servers.input)

  await page.getByRole('main').getByRole('button', { name: 'New location' }).click()
  const dialog = page.getByRole('dialog', { name: 'New location' })
  await expect(dialog).toBeVisible()

  // Nothing is sent until the name and the folder are right
  await dialog.getByRole('button', { name: 'Add location' }).click()
  await expect(dialog.getByText('Enter a name.')).toBeVisible()
  await expect(dialog.getByText('Enter a value.')).toBeVisible()
  await dialog.getByLabel('Name', { exact: true }).fill('Films')
  await dialog.getByLabel('Folder').fill(servers.output)
  await dialog.getByLabel('Name', { exact: true }).fill('E2E-in')
  await dialog.getByRole('button', { name: 'Add location' }).click()
  await expect(dialog.getByText('This name is already in use.')).toBeVisible()

  await dialog.getByLabel('Name', { exact: true }).fill('Films & series')
  await expect(dialog.getByLabel('Short name')).toHaveValue('films-series')
  await expect(dialog.getByText('location://films-series/')).toBeVisible()
  await settled(page)
  await page.screenshot({ path: `${screenshots}/new-location.png` })
  await dialog.getByRole('button', { name: 'Add location' }).click()
  await expect(dialog).toHaveCount(0)

  // It shows when the server says it changed
  const films = list.locator('[data-location="films-series"]')
  await expect(films).toContainText('Films & series')
  await expect(films).toContainText(servers.output)
  const added = (await (await request.get('/api/v1/locations')).json()) as { name: string; settings: Record<string, string> }[]
  expect(added.find((location) => location.name === 'films-series')).toMatchObject({ title: 'Films & series', settings: { path: servers.output } })
  await page.screenshot({ path: `${screenshots}/locations.png` })

  await films.getByRole('button', { name: 'More for Films & series' }).click()
  await page.getByRole('menuitem', { name: 'Edit' }).click()
  const editing = page.getByRole('dialog', { name: 'Edit Films & series' })
  await editing.getByLabel('Name', { exact: true }).fill('Films on the NAS')
  await editing.getByRole('button', { name: 'Save' }).click()
  await expect(editing).toHaveCount(0)

  // Called something else wherever it's shown, its address and its links as before
  await expect(films).toContainText('Films on the NAS')
  const side = page.getByRole('navigation', { name: 'Sections' }).getByRole('link', { name: /^Films on the NAS/ })
  await side.click()
  await expect(page).toHaveURL(/\/locations\/films-series$/)
  await expect(page.getByRole('heading', { name: 'Films on the NAS', level: 1 })).toBeVisible()
  await page.goto('/locations')
  await films.getByRole('button', { name: 'More for Films on the NAS' }).click()
  await page.getByRole('menuitem', { name: 'Remove' }).click()
  const confirm = page.getByRole('dialog', { name: 'Remove Films on the NAS?' })
  await confirm.getByRole('button', { name: 'Remove' }).click()
  await expect(confirm).toHaveCount(0)
  await expect(films).toHaveCount(0)
})

test('a new location takes the short name typed, checked, and one made from its name again once it is emptied', async ({ page, request }) => {
  await request.delete('/api/v1/locations/series')
  await page.goto('/locations')
  await page.getByRole('main').getByRole('button', { name: 'New location' }).click()
  const dialog = page.getByRole('dialog', { name: 'New location' })
  const name = dialog.getByLabel('Name', { exact: true })
  const short = dialog.getByLabel('Short name')
  await name.fill('Films on the NAS')
  await dialog.getByLabel('Folder').fill(servers.output)
  await short.fill('My series')
  await dialog.getByRole('button', { name: 'Add location' }).click()
  await expect(dialog.getByText('Use lowercase letters, digits and hyphens.')).toBeVisible()
  await short.fill('e2e-in')
  await expect(dialog.getByText('This short name is already in use.')).toBeVisible()
  await short.fill('')
  await name.focus()
  await expect(short).toHaveValue('films-on-the-nas')
  // Typed, it stays whatever the name is
  await short.fill('series')
  await name.fill('All films')
  await expect(short).toHaveValue('series')
  await dialog.getByRole('button', { name: 'Add location' }).click()
  await expect(dialog).toHaveCount(0)
  await expect(page.getByTestId('locations').locator('[data-location="series"]')).toContainText('All films')
  await request.delete('/api/v1/locations/series')
})

test('a location whose share is not mounted says so, its transfers wait for it, and it can be used without it', async ({ page }) => {
  const missing = { path: servers.input, backend: null, backendType: null, available: null, total: null, missing: 'nas:/films', silent: false }
  let mounted = false
  await page.route('**/api/v1/locations/e2e-in/details', (route) => (mounted ? route.continue() : route.fulfill({ json: missing })))
  await page.route('**/api/v1/locations/e2e-in/use-without-mount', (route) => {
    mounted = true
    return route.fulfill({ json: { ...missing, missing: null, available: 10e9, total: 100e9 } })
  })
  await page.goto('/locations')
  const row = page.locator('[data-location="e2e-in"]')
  await expect(row.getByTestId('location-missing')).toHaveText('Not mounted')
  await expect(row).toContainText("nas:/films isn't mounted")
  await expect(row.getByTestId('location-space')).toHaveCount(0)
  await settled(page)
  await page.screenshot({ path: `${screenshots}/location-missing.png` })
  await row.getByRole('button', { name: 'More for e2e-in' }).click()
  await page.getByRole('menuitem', { name: 'Use local folder…' }).click()
  const confirm = page.getByRole('dialog', { name: 'Use e2e-in without nas:/films?' })
  await confirm.getByRole('button', { name: 'Use local folder' }).click()
  await expect(confirm).toHaveCount(0)
  await expect(row.getByTestId('location-missing')).toHaveCount(0)
  await expect(row.getByTestId('location-space')).toHaveText('10 GB free of 100 GB')
})

test('a location is edited in place, its kind kept and its password kept unless typed again', async ({ page, request }) => {
  await request.delete('/api/v1/locations/cloud')
  await request.post('/api/v1/locations', {
    data: { name: 'cloud', kind: 'webdav', settings: { url: 'https://dav.example.test/me/', user: 'me', password: 'a secret' } },
  })
  await page.goto('/locations')
  const cloud = page.getByTestId('locations').locator('[data-location="cloud"]')
  await cloud.getByRole('button', { name: 'More for cloud' }).click()
  await page.getByRole('menuitem', { name: 'Edit' }).click()

  const dialog = page.getByRole('dialog', { name: 'Edit cloud' })
  await expect(dialog.getByText('Kind: WebDAV')).toBeVisible()
  await expect(dialog.getByText('Short name: cloud')).toBeVisible()
  await expect(dialog.getByLabel('Name', { exact: true })).toHaveValue('cloud')
  await expect(dialog.getByLabel('URL', { exact: true })).toHaveValue('https://dav.example.test/me/')
  await expect(dialog.getByLabel('Password', { exact: true })).toHaveValue('')
  await dialog.getByLabel('URL', { exact: true }).fill('https://dav.example.test/you/')
  await settled(page)
  await page.screenshot({ path: `${screenshots}/edit-location.png` })
  await dialog.getByRole('button', { name: 'Save' }).click()
  await expect(dialog).toHaveCount(0)

  await expect(cloud).toContainText('https://dav.example.test/you/')
  const saved = (await (await request.get('/api/v1/locations')).json()) as { name: string; settings: Record<string, string>; secrets: string[] }[]
  expect(saved.find((location) => location.name === 'cloud')).toMatchObject({ settings: { url: 'https://dav.example.test/you/', user: 'me' }, secrets: ['password'] })
  await request.delete('/api/v1/locations/cloud')
})

test('a location is tested from its row, and what is typed from its dialog before it is kept', async ({ page }) => {
  await page.goto('/locations')
  const input = page.getByTestId('locations').locator('[data-location="e2e-in"]')
  await input.getByRole('button', { name: 'More for e2e-in' }).click()
  await page.getByRole('menuitem', { name: 'Test' }).click()
  await expect(toast(page, 'Connection successful')).toBeVisible()
  await expect(toastDescription(page, 'Read and write access confirmed.')).toBeVisible()

  await page.getByRole('main').getByRole('button', { name: 'New location' }).click()
  const dialog = page.getByRole('dialog', { name: 'New location' })
  await dialog.getByLabel('Name', { exact: true }).fill('films')
  // A file isn't a folder to save into
  await dialog.getByLabel('Folder').fill('/etc/hostname')
  await dialog.getByRole('button', { name: 'Test' }).click()
  await expect(toast(page, "Connection failed")).toBeVisible()
  await expect(toastDescription(page, 'Read access confirmed, but writing failed')).toBeVisible()
  await dialog.getByLabel('Folder').fill(servers.output)
  await dialog.getByRole('button', { name: 'Test' }).click()
  await expect(toast(page, 'Connection successful').first()).toBeVisible()
  await settled(page)
  await page.screenshot({ path: `${screenshots}/test-location.png` })
  // Nothing was kept
  await dialog.getByRole('button', { name: 'Cancel' }).click()
  await expect(page.getByTestId('locations').locator('[data-location="films"]')).toHaveCount(0)
})

test("each location says how much room it has, a folder its disk's, and leads to its files from anywhere on its row", async ({ page }) => {
  await page.goto('/locations')
  const row = page.locator('[data-location="e2e-in"]')
  await expect(row.getByTestId('location-space')).toHaveText(/^\d[\d.]* [kMGT]?B free of \d[\d.]* [kMGT]?B$/)
  // And where it really is, in the same words whatever its kind
  await expect(row.getByTestId('location-path')).toHaveText(`Path: ${servers.input}`)
  await expect(row.getByTestId('location-backend')).toHaveText(/^Storage: \S+/)
  // Its menu is a button of its own on it
  await row.getByRole('button', { name: 'More for e2e-in' }).click()
  await expect(page.getByRole('menuitem', { name: 'Edit' })).toBeVisible()
  await page.keyboard.press('Escape')
  await expect(page).toHaveURL(/\/locations$/)
  await row.click()
  await expect(page).toHaveURL(/\/locations\/e2e-in$/)
})

test('a location added elsewhere shows without reloading', async ({ page, request }) => {
  await page.goto('/locations')
  await expect(page.locator('[data-location="e2e-in"]')).toBeVisible()
  // Once connected, the list was loaded again for the events; only the event can show what comes now
  await expect(page.getByTestId('status')).toHaveText('Connected')
  await request.post('/api/v1/locations', { data: { name: 'elsewhere', kind: 'folder', settings: { path: servers.output } } })
  await expect(page.locator('[data-location="elsewhere"]')).toBeVisible()
})

test('a WebDAV location is added with its URL, user name and password, which is never shown again', async ({ page, request }) => {
  await request.delete('/api/v1/locations/cloud')
  await page.goto('/locations')
  await page.getByRole('main').getByRole('button', { name: 'New location' }).click()
  const dialog = page.getByRole('dialog', { name: 'New location' })
  await dialog.getByRole('combobox').click()
  await page.getByRole('option', { name: 'WebDAV' }).click()
  await dialog.getByLabel('Name', { exact: true }).fill('cloud')
  await dialog.getByLabel('URL', { exact: true }).fill('https://dav.example.test/remote.php/dav/files/me/')
  await dialog.getByLabel('User name', { exact: true }).fill('me')
  await dialog.getByLabel('Password', { exact: true }).fill('a secret')
  await settled(page)
  await page.screenshot({ path: `${screenshots}/new-webdav-location.png` })
  await dialog.getByRole('button', { name: 'Add location' }).click()
  await expect(dialog).toHaveCount(0)

  const cloud = page.getByTestId('locations').locator('[data-location="cloud"]')
  await expect(cloud).toContainText('https://dav.example.test/remote.php/dav/files/me/')
  await expect(cloud).toContainText('me')
  await expect(cloud).not.toContainText('a secret')
  const added = (await (await request.get('/api/v1/locations')).json()) as { name: string; kind: string; settings: Record<string, string> }[]
  expect(added.find((location) => location.name === 'cloud')).toMatchObject({ kind: 'webdav', settings: { url: 'https://dav.example.test/remote.php/dav/files/me/', user: 'me' } })
  expect(JSON.stringify(added)).not.toContain('a secret')
  await request.delete('/api/v1/locations/cloud')
})

test('an SFTP location is added with a password, its host key confirmed first, then signs in with a key and refuses another host key', async ({ page, request }) => {
  await request.delete('/api/v1/locations/nas')
  await page.goto('/locations')
  await page.getByRole('main').getByRole('button', { name: 'New location' }).click()
  const dialog = page.getByRole('dialog', { name: 'New location' })
  await dialog.getByRole('combobox').click()
  await page.getByRole('option', { name: 'SFTP' }).click()
  await dialog.getByLabel('Name', { exact: true }).fill('nas')
  await dialog.getByLabel('Server', { exact: true }).fill(servers.sftp)
  await dialog.getByLabel('User name', { exact: true }).fill('me')
  await dialog.getByLabel('Password', { exact: true }).fill('secret')
  await dialog.getByLabel('Folder', { exact: true }).fill('upload')
  await settled(page)
  await page.screenshot({ path: `${screenshots}/new-sftp-location.png` })
  // Its host key is shown before anything is signed in with, so a wrong password doesn't matter yet, and is the server's
  await dialog.getByLabel('Password', { exact: true }).fill('wrong')
  await dialog.getByRole('button', { name: 'Test', exact: true }).click()
  const confirmation = dialog.getByTestId('location-confirm')
  await expect(confirmation).toContainText('Confirm: Host key')
  await expect(confirmation).toContainText(servers.sftpHostKey)
  // Whatever is typed then, it's asked for anew
  await dialog.getByLabel('Password', { exact: true }).fill('secret')
  await expect(confirmation).toHaveCount(0)
  await dialog.getByRole('button', { name: 'Add location' }).click()
  await expect(confirmation).toContainText(servers.sftpHostKey)
  await settled(page)
  await page.screenshot({ path: `${screenshots}/confirm-host-key.png` })
  await confirmation.getByRole('button', { name: 'Confirm and continue' }).click()
  await expect(dialog).toHaveCount(0)

  // It's kept with the location, which works, saying how much room the server has
  const nas = page.getByTestId('locations').locator('[data-location="nas"]')
  const learned = ((await (await request.get('/api/v1/locations')).json()) as { name: string; settings: Record<string, string> }[]).find(({ name }) => name === 'nas')
  expect(Object.values(learned!.settings)).toContain(servers.sftpHostKey)
  await expect(nas.getByTestId('location-path')).toHaveText('Path: ~/upload')
  await expect(nas.getByTestId('location-backend')).toHaveText(`Storage: ${servers.sftp}:22 (SFTP)`)
  await expect(nas.getByTestId('location-space')).toHaveText(/ free of /)
  await nas.getByRole('button', { name: 'More for nas' }).click()
  await page.getByRole('menuitem', { name: 'Test' }).click()
  await expect(toast(page, 'Connection successful')).toBeVisible()
  await expect(toastDescription(page, 'Read and write access confirmed.')).toBeVisible()

  // The key, pasted into its field of several lines, signs in without the password
  await nas.getByRole('button', { name: 'More for nas' }).click()
  await page.getByRole('menuitem', { name: 'Edit' }).click()
  const editing = page.getByRole('dialog', { name: 'Edit nas' })
  const key = editing.getByLabel('Private key', { exact: true })
  await expect(key).toHaveJSProperty('tagName', 'TEXTAREA')
  // For another server, the password has to be typed again
  const password = editing.getByLabel('Password', { exact: true })
  await expect(password).toHaveAttribute('placeholder', 'Saved. Type to replace.')
  await editing.getByLabel('Server', { exact: true }).fill('elsewhere.test')
  await expect(password).toHaveAttribute('placeholder', 'Enter it again for the new server')
  await editing.getByLabel('Server', { exact: true }).fill(servers.sftp)
  await expect(password).toHaveAttribute('placeholder', 'Saved. Type to replace.')
  await key.fill(servers.sftpKey)
  await settled(page)
  await page.screenshot({ path: `${screenshots}/edit-sftp-location.png` })
  await editing.getByRole('button', { name: 'Save' }).click()
  await expect(editing).toHaveCount(0)
  // Every setting but the secrets kept is sent; the password, sent empty, is gone
  const settings = { host: servers.sftp, user: 'me', folder: 'upload', hostKey: servers.sftpHostKey }
  const keyOnly = await request.put('/api/v1/locations/nas', { data: { settings: { ...settings, password: '' } } })
  expect(keyOnly.ok()).toBe(true)
  expect((await keyOnly.json()).secrets).toEqual(['privateKey'])
  const tried = await request.post('/api/v1/locations/nas/test')
  expect(await tried.json()).toEqual({ written: true })

  // A server with another host key is refused
  const other = await request.put('/api/v1/locations/nas', { data: { settings: { ...settings, hostKey: 'SHA256:AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA' } } })
  expect(other.ok()).toBe(true)
  await nas.getByRole('button', { name: 'More for nas' }).click()
  await page.getByRole('menuitem', { name: 'Test' }).click()
  await expect(toast(page, "Connection failed")).toBeVisible()
  await expect(toastDescription(page, `The server's host key (${servers.sftpHostKey}) doesn't match the saved fingerprint`)).toBeVisible()
  await request.delete('/api/v1/locations/nas')
})

test('an SMB location is added with its share and a password, saved to in a folder made for it, and read from, encrypted too', async ({ page, request }) => {
  await request.delete('/api/v1/locations/share')
  await page.goto('/locations')
  await page.getByRole('main').getByRole('button', { name: 'New location' }).click()
  const dialog = page.getByRole('dialog', { name: 'New location' })
  await dialog.getByRole('combobox').click()
  await page.getByRole('option', { name: 'SMB' }).click()
  await dialog.getByLabel('Name', { exact: true }).fill('share')
  await dialog.getByLabel('Server', { exact: true }).fill(servers.smb)
  await dialog.getByLabel('Share', { exact: true }).fill('media')
  await dialog.getByLabel('Folder', { exact: true }).fill('films/new')
  await dialog.getByLabel('User name', { exact: true }).fill('me')
  await dialog.getByLabel('Password', { exact: true }).fill('secret')
  await settled(page)
  await page.screenshot({ path: `${screenshots}/new-smb-location.png` })
  await dialog.getByRole('button', { name: 'Add location' }).click()
  await expect(dialog).toHaveCount(0)

  const share = page.getByTestId('locations').locator('[data-location="share"]')
  await expect(share.getByTestId('location-path')).toHaveText('Path: /films/new')
  await expect(share.getByTestId('location-backend')).toHaveText(`Storage: //${servers.smb}/media (SMB)`)
  await expect(share.getByTestId('location-space')).toHaveText(/ free of /)

  // A file goes there and comes back the same, over the share that only takes encrypted requests
  const settings = { host: servers.smb, user: 'me', folder: 'films/new' }
  const sealed = await request.put('/api/v1/locations/share', { data: { settings: { ...settings, share: 'sealed' } } })
  expect(sealed.ok()).toBe(true)
  const copy = async (reference: string, destination: string) => {
    const added = (await (await request.post('/api/v1/jobs', { data: { reference, destination } })).json()) as { id: string }
    await expect.poll(async () => ((await (await request.get(`/api/v1/jobs/${added.id}`)).json()) as { state: string }).state, { timeout: 30_000 }).toBe('Completed')
    await request.delete(`/api/v1/jobs/${added.id}`)
  }
  await copy('location://e2e-in/hello.bin', 'location://share/copied/')
  await copy('location://share/copied/hello.bin', 'location://e2e-out/from-smb/')
  const items = async (path: string) => (await (await request.get(path)).json()) as { name: string; size: number }[]
  expect(await items('/api/v1/locations/share/items?path=copied')).toMatchObject([{ name: 'hello.bin', size: 2097152 }])
  expect(await items('/api/v1/locations/e2e-out/items?path=from-smb')).toMatchObject([{ name: 'hello.bin', size: 2097152 }])
  expect(await (await request.post('/api/v1/locations/share/test')).json()).toEqual({ written: true })

  // What's wrong is said
  const refused = await request.post('/api/v1/locations/test', { data: { kind: 'smb', settings: { ...settings, share: 'media', password: 'wrong' } } })
  expect(await refused.text()).toContain('The server refused the user name or password')
  const missing = await request.post('/api/v1/locations/test', { data: { kind: 'smb', settings: { ...settings, share: 'nope', password: 'secret' } } })
  expect(await missing.text()).toContain("There's no share 'nope'")
  await request.delete('/api/v1/locations/share')
})
