import { expect, test, type Page } from '@playwright/test'
import { accountPage, answerAccountPage } from './account-page'
import { newOf, sendTo } from './new'
import { screenshots, servers, settled } from './servers'

// The sections and the settings' pages, and what's missing made where it's needed
test.use({ baseURL: servers.open })

const sidebar = (page: Page) => page.getByRole('navigation', { name: 'Sections' })

test('the side bar has the transfers and the plugins\' pages, the locations, and at its foot the settings, which have the rest, and About', async ({ page }) => {
  await answerAccountPage(page)
  await page.goto('/transfers')
  const sections = sidebar(page)
  // The plugins' pages after the transfers, and each location, leading to its files, under Locations
  await expect(sections.getByRole('link')).toHaveText([/^Transfers/, 'Real-Debrid', 'Locations', /^downloads/, 'Settings', 'About'])
  await expect(sections.getByRole('button', { name: 'New location' })).toBeEnabled()

  const settings = page.getByRole('navigation', { name: 'Settings' })
  for (const [from, name, path, title, tab, shows] of [
    [sections, 'Real-Debrid', accountPage, 'Real-Debrid', 'Real-Debrid', 'plugin-page'],
    [sections, 'Locations', '/locations', 'Locations', 'Locations', 'locations'],
    [sections, 'downloads', '/locations/downloads', 'downloads', 'downloads – Locations', 'files'],
    [sections, 'Settings', '/settings/transfers', 'Transfers', 'Transfers – Settings', 'transfers'],
    [settings, 'Plugins', '/settings/plugins', 'Plugins', 'Plugins – Settings', 'plugins'],
    [settings, 'Accounts', '/settings/accounts', 'Accounts', 'Accounts – Settings', 'services'],
    [settings, 'Access', '/settings/access', 'Access', 'Access – Settings', 'keys'],
    [sections, 'About', '/about', 'About', 'About', 'naqel'],
  ] as const) {
    // A location's has its free space after its name, once its storage said it
    const link = new RegExp(`^${name}`)
    await from.getByRole('link', { name: link }).click()
    await expect(page).toHaveURL(new RegExp(`${path}$`))
    await expect(page.getByRole('heading', { name: title, level: 1 })).toBeVisible()
    await expect(page.getByTestId(shows)).toBeVisible()
    await expect(page).toHaveTitle(`${tab} – Naqel`)
    // Only it is current, but in the settings, which stay current in the side bar on each of their pages
    await expect(sections.locator('[aria-current="page"]')).toHaveText([from === settings ? 'Settings' : link])
    if (from === settings) await expect(settings.locator('[aria-current="page"]')).toHaveText([name])
  }
  await settled(page)
  await page.screenshot({ path: `${screenshots}/sidebar.png`, fullPage: true })
})

test('About says which Naqel it is, links to the project, and lists the libraries with their licences', async ({ page, request }) => {
  const info = (await (await request.get('/api/info')).json()) as { version: string }
  await page.goto('/about')
  const naqel = page.getByTestId('naqel')
  await expect(naqel).toContainText(info.version)
  await expect(naqel).toContainText('Server')
  await expect(naqel).toContainText('Locations only')
  const source = page.getByTestId('links').getByRole('link', { name: /Source code/ })
  await expect(source).toHaveAttribute('href', 'https://github.com/Proless/Naqel')
  await expect(source).toHaveAttribute('target', '_blank')
  const libraries = page.getByTestId('libraries')
  await expect(libraries.getByRole('listitem').filter({ hasText: 'Vue Router' })).toContainText('MIT')
  await expect(libraries.getByRole('listitem').filter({ hasText: 'NuGet client' })).toContainText('Apache-2.0')
  // A server has no desktop app in it
  await expect(libraries).not.toContainText('Avalonia')
  await settled(page)
  await page.screenshot({ path: `${screenshots}/about.png`, fullPage: true })
})

// On the server for the tests that change things
test.describe('on a server whose locations change', () => {
  test.use({ baseURL: servers.actions })

  test("a location is made where one's chosen, in New and for the default location", async ({ page, request }) => {
    for (const name of ['e2e-made', 'e2e-default']) await request.delete(`/api/v1/locations/${name}`)
    await page.goto('/transfers')
    const adding = newOf(page)
    await page.getByTestId('new-transfer').click()
    await sendTo(page, 'New location…')

    const making = page.getByRole('dialog', { name: 'New location' })
    await making.getByLabel('Name', { exact: true }).fill('e2e-made')
    await making.getByLabel('Folder').fill(servers.output)
    await settled(page)
    await page.screenshot({ path: `${screenshots}/new-location-in-new.png` })
    await making.getByRole('button', { name: 'Add location' }).click()
    await expect(making).toHaveCount(0)
    // New stays open, and goes on with the location made
    await expect(adding.getByRole('combobox', { name: 'To', exact: true })).toContainText('e2e-made')
    // And has it to choose files from
    await adding.getByRole('button', { name: 'Choose files' }).click()
    await page.getByRole('menuitem', { name: 'From a location…' }).click()
    const choosing = page.getByRole('dialog', { name: 'Choose files' })
    await choosing.getByRole('combobox', { name: 'Location' }).click()
    await page.getByRole('option', { name: 'e2e-made' }).click()
    await expect(choosing.getByTestId('location-browser')).toBeVisible()
    await choosing.getByRole('button', { name: 'Cancel' }).click()
    await adding.getByRole('button', { name: 'Cancel' }).click()

    await page.goto('/settings')
    const section = page.getByTestId('transfers')
    await section.getByRole('combobox', { name: 'Default location' }).click()
    await page.getByRole('option', { name: 'New location…' }).click()
    const again = page.getByRole('dialog', { name: 'New location' })
    await again.getByLabel('Name', { exact: true }).fill('e2e-default')
    await again.getByLabel('Folder').fill(servers.output)
    await again.getByRole('button', { name: 'Add location' }).click()
    await expect(again).toHaveCount(0)
    // Chosen, to save with the rest
    await expect(section.getByRole('combobox', { name: 'Default location' })).toContainText('e2e-default')
    await expect(section.getByRole('button', { name: 'Save' })).toBeEnabled()
    await section.getByRole('button', { name: 'Undo changes' }).click()

    for (const name of ['e2e-made', 'e2e-default']) expect((await request.delete(`/api/v1/locations/${name}`)).ok()).toBeTruthy()
  })
})
