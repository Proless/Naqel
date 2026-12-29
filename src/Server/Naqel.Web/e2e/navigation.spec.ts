import { expect, test, type Page } from '@playwright/test'
import { accountPage, answerAccountPage } from './account-page'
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
