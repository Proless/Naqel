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
  // Its files are behind its whole row
  await page.goto('/locations')
  await films.click()
  await expect(page).toHaveURL(/\/locations\/films-series$/)
  await page.goto('/locations')
  await films.getByRole('button', { name: 'More for Films on the NAS' }).click()
  await page.getByRole('menuitem', { name: 'Remove' }).click()
  const confirm = page.getByRole('dialog', { name: 'Remove Films on the NAS?' })
  await confirm.getByRole('button', { name: 'Remove' }).click()
  await expect(confirm).toHaveCount(0)
  await expect(films).toHaveCount(0)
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
