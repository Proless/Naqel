import { expect, test, type APIRequestContext, type Page } from '@playwright/test'
import { ensureLocations, screenshots, servers, setAppearance, settled } from './servers'

type Settings = { maxActiveJobs: number; maxActiveJobsPerHost: number; connectionsPerJob: number; maxBytesPerSecond: number; defaultDestination: string | null; startFollowUps: boolean; pluginSources: Source[] }
type Source = { name: string; address: string; enabled: boolean; builtIn: boolean }

const settingsOf = async (request: APIRequestContext) => (await (await request.get('/api/v1/settings')).json()) as Settings
const toast = (page: Page, text: string) => page.locator('[data-slot="title"]', { hasText: text })

// The settings are a page each, at its own address, chosen in a menu of their own beside the page, which on a narrow
// screen is a page itself
test.describe('the settings pages', () => {
  test.use({ baseURL: servers.open })
  const menu = (page: Page) => page.getByRole('navigation', { name: 'Settings' })
  const pages = ['Transfers', 'Plugins', 'Accounts', 'Access', 'Appearance', 'Language']

  test('are chosen in their menu, each at its address, and /settings and a page there isn\'t show the first', async ({ page }) => {
    await page.goto('/settings')
    await expect(page).toHaveURL(/\/settings\/transfers$/)
    await expect(menu(page).getByRole('link')).toHaveText(pages)
    await expect(menu(page).getByRole('link', { name: 'Transfers' })).toHaveAttribute('aria-current', 'page')
    await expect(page.getByTestId('transfers')).toBeVisible()

    // The menu stands beside the page
    const side = (await menu(page).boundingBox())!
    const section = (await page.getByTestId('transfers').boundingBox())!
    expect(side.x + side.width).toBeLessThanOrEqual(section.x)
    expect(Math.abs(side.y - section.y)).toBeLessThan(side.height)

    await menu(page).getByRole('link', { name: 'Appearance' }).click()
    await expect(page).toHaveURL(/\/settings\/appearance$/)
    await expect(page.getByTestId('appearance')).toBeVisible()
    await expect(page.getByTestId('transfers')).toHaveCount(0)
    await expect(menu(page).getByRole('link', { name: 'Appearance' })).toHaveAttribute('aria-current', 'page')
    await settled(page)
    await page.screenshot({ path: `${screenshots}/settings-appearance.png` })

    await page.goBack()
    await expect(page.getByTestId('transfers')).toBeVisible()
    await page.goto('/settings/nothing')
    await expect(page).toHaveURL(/\/settings\/transfers$/)
  })

  test('have a menu of their own on a narrow screen, which each leads back to', async ({ page }) => {
    await page.setViewportSize({ width: 800, height: 900 })
    await page.goto('/settings')
    await expect(page).toHaveURL(/\/settings$/)
    await expect(page.getByRole('heading', { name: 'Settings', level: 1 })).toBeVisible()
    await expect(menu(page).getByRole('link')).toHaveText(pages)
    // With what the side bar has at its foot on a wide screen
    await expect(page.getByTestId('status')).toHaveText('Connected')
    await expect(page.getByTestId('theme')).toBeVisible()
    await settled(page)
    await page.screenshot({ path: `${screenshots}/settings-menu.png` })

    await menu(page).getByRole('link', { name: 'Language' }).click()
    await expect(page.getByTestId('language')).toBeVisible()
    await expect(menu(page)).toHaveCount(0)
    await expect(page.getByRole('navigation', { name: 'Sections' }).getByRole('link', { name: 'Settings' })).toHaveAttribute('aria-current', 'page')
    await page.getByRole('link', { name: 'Back to Settings' }).click()
    await expect(menu(page)).toBeVisible()

    // About has no section of its own here, so it's below the menu
    await page.getByRole('main').getByRole('link', { name: 'About' }).click()
    await expect(page).toHaveURL('/about')
    await expect(page.getByRole('navigation', { name: 'Sections' }).getByRole('link', { name: 'Settings' })).toHaveAttribute('aria-current', 'page')
    await page.getByRole('link', { name: 'Back to Settings' }).click()
    await expect(menu(page)).toBeVisible()
  })

  test('have a page for each plugin with settings, reached from its row, and one for the plugin sources', async ({ page }) => {
    await page.goto('/settings/plugins')
    await page.locator('[data-plugin="Naqel.Plugin.BitTorrent"]').getByRole('link', { name: 'Settings' }).click()
    await expect(page).toHaveURL('/settings/plugins/bittorrent')
    await expect(page).toHaveTitle('BitTorrent – Plugins – Naqel')
    await expect(page.getByRole('heading', { name: 'BitTorrent', level: 1 })).toBeVisible()
    await expect(menu(page).getByRole('link', { name: 'Plugins' })).toHaveAttribute('aria-current', 'page')
    const settings = page.getByTestId('plugin-settings')
    // Its settings in its groups' sheets, saved together at the end of the last
    await expect(settings.getByRole('region', { name: 'Seeding' }).getByLabel('Seeding ratio')).toBeVisible()
    await expect(settings.getByRole('region', { name: 'Network' }).getByLabel('Port', { exact: true })).toBeVisible()
    await expect(settings.getByRole('region', { name: 'Network' }).getByRole('button', { name: 'Save settings' })).toBeVisible()
    await expect(settings.getByRole('region', { name: 'BitTorrent' }).getByRole('button', { name: 'Save settings' })).toHaveCount(0)
    await settled(page)
    await page.screenshot({ path: `${screenshots}/settings-plugin.png`, fullPage: true })
    await page.getByRole('link', { name: 'Back to Plugins' }).click()
    await expect(page).toHaveURL('/settings/plugins')

    await page.getByTestId('plugin-sources').click()
    await expect(page.getByRole('heading', { name: 'Plugin sources', level: 1 })).toBeVisible()
    await expect(menu(page).getByRole('link', { name: 'Plugins' })).toHaveAttribute('aria-current', 'page')
    // A plugin without a page, such as WebDAV, which has nothing to set, is sent to the plugins
    await page.goto('/settings/plugins/webdav')
    await expect(page).toHaveURL(/\/settings\/plugins$/)
  })
})

test.describe("Naqel's settings", () => {
  test.use({ baseURL: servers.actions })
  let before: Settings

  test.beforeEach(async ({ request }) => {
    await ensureLocations(request)
    before = await settingsOf(request)
  })
  // The other tests on this server keep the settings they had
  test.afterEach(async ({ request }) => {
    await request.put('/api/v1/settings', { data: before })
  })

  test('the transfers settings are checked, saved and undone, and follow a change from elsewhere', async ({ page, request }) => {
    await page.goto('/settings')
    const section = page.getByTestId('transfers')
    const atOnce = section.getByLabel('Simultaneous transfers', { exact: true })
    await expect(atOnce).toHaveValue(String(before.maxActiveJobs))
    await expect(section.getByRole('button', { name: 'Save' })).toBeDisabled()

    // A change made elsewhere shows while nothing is typed
    await request.put('/api/v1/settings', { data: { ...before, connectionsPerJob: 6 } })
    await expect(section.getByLabel('Connections per transfer')).toHaveValue('6')

    await atOnce.fill('5')
    await expect(section.getByLabel('Simultaneous transfers per site')).toHaveValue('')
    await section.getByLabel('Simultaneous transfers per site').fill('2')
    await section.getByLabel('Speed limit (KB/s)').fill('750')
    await section.getByRole('combobox', { name: 'Default location' }).click()
    await page.getByRole('option', { name: /e2e-out/ }).click()
    await section.getByRole('textbox', { name: 'Folder' }).fill('incoming')
    await expect(section.getByRole('switch', { name: 'Automatically open downloaded torrent files' })).toBeChecked()
    await section.getByRole('switch', { name: 'Automatically open downloaded torrent files' }).click()
    // A file that's there is kept, the new one beside it, unless the user says otherwise
    await expect(section.getByRole('radio', { name: 'Keep both' })).toBeChecked()
    await section.getByRole('radio', { name: 'Replace' }).check()
    await settled(page)
    await page.screenshot({ path: `${screenshots}/settings.png`, fullPage: true })
    await section.getByRole('button', { name: 'Save' }).click()
    await expect(toast(page, 'Settings saved')).toBeVisible()
    expect(await settingsOf(request)).toMatchObject({ maxActiveJobs: 5, maxActiveJobsPerHost: 2, connectionsPerJob: 6, maxBytesPerSecond: 750_000, defaultDestination: 'location://e2e-out/incoming/', writeMode: 'Overwrite', startFollowUps: false })
    await expect(section.getByRole('button', { name: 'Save' })).toBeDisabled()

    await atOnce.fill('9')
    // A number is taken when the field is left
    await atOnce.press('Tab')
    await section.getByRole('button', { name: 'Undo changes' }).click()
    await expect(atOnce).toHaveValue('5')

    // A location is the default whichever folder of it is
    await page.goto('/locations')
    await expect(page.locator('[data-location="e2e-out"]').getByText('Default', { exact: true })).toBeVisible()
  })

  test('the plugin sources are listed after the one that comes with Naqel, and added, named, turned off and checked', async ({ page, request }) => {
    await page.goto('/settings/plugin-sources')
    const section = page.getByRole('region', { name: 'Plugin sources' })
    await expect(section.getByTestId('bundled-source')).toContainText('Built-in')
    await expect(section.getByTestId('bundled-source')).toContainText('/app/plugins')
    await expect(section.locator('[data-source]')).toHaveCount(before.pluginSources.length)

    // A source without a name or an address isn't saved
    await section.getByTestId('add-source').click()
    const added = section.locator('[data-source]').last()
    await section.getByRole('button', { name: 'Save' }).click()
    await expect(added).toContainText('Enter a name')
    await expect(added).toContainText('Enter a NuGet feed or a folder on the server')
    // Typed without a name, it's named after its address
    await added.getByLabel('Address').fill('/e2e/packages/')
    await added.getByLabel('Address').blur()
    await expect(added.getByLabel('Name')).toHaveValue('packages')
    await added.getByRole('switch').click()
    await settled(page)
    await page.screenshot({ path: `${screenshots}/plugin-sources.png` })
    await section.getByRole('button', { name: 'Save' }).click()
    await expect(toast(page, 'Plugin sources saved')).toBeVisible()
    expect((await settingsOf(request)).pluginSources).toEqual([...before.pluginSources, { name: 'packages', address: '/e2e/packages/', enabled: false, builtIn: false }])

    // Moved to the top, it's searched first after the one that comes with Naqel
    await section.getByRole('button', { name: 'Move packages up' }).click()
    await section.getByRole('button', { name: 'Save' }).click()
    await expect.poll(async () => (await settingsOf(request)).pluginSources[0]?.name).toBe('packages')
  })

  test('a location is made the default from its menu', async ({ page, request }) => {
    await request.put('/api/v1/settings', { data: { ...before, defaultDestination: null } })
    await page.goto('/locations')
    const row = page.locator('[data-location="e2e-in"]')
    await row.getByRole('button', { name: 'More for e2e-in' }).click()
    await page.getByRole('menuitem', { name: 'Set as default' }).click()
    await expect(row.getByText('Default', { exact: true })).toBeVisible()
    expect((await settingsOf(request)).defaultDestination).toBe('location://e2e-in/')
  })
})

// FR-WEB-15: light or dark, chosen once for every browser and the desktop app's window
test.describe('the appearance', () => {
  test.use({ baseURL: servers.actions })
  test.afterEach(({ request }) => setAppearance(request, { scheme: 'System' }))

  test('is chosen in Settings, takes effect at once, and shows in every browser', async ({ page, browser }) => {
    await page.emulateMedia({ colorScheme: 'light' })
    await page.goto('/settings/appearance')
    const html = page.locator('html')
    const appearance = page.getByTestId('appearance')
    await expect(html).not.toHaveClass(/\bdark\b/)
    await expect(appearance.getByRole('radio', { name: 'System', exact: true })).toBeChecked()
    const other = await browser.newPage({ colorScheme: 'light', baseURL: servers.actions })
    await other.goto('/transfers')
    await expect(other.getByTestId('status')).toHaveText('Connected')

    await appearance.getByText('Dark', { exact: true }).click()

    await expect(html).toHaveClass(/\bdark\b/)
    await expect(appearance.getByRole('radio', { name: 'Dark' })).toBeChecked()
    // The other browser follows the settings' event
    await expect(other.locator('html')).toHaveClass(/\bdark\b/)
    // And again after a reload
    await page.reload()
    await expect(html).toHaveClass(/\bdark\b/)
    await settled(page)
    await page.screenshot({ path: `${screenshots}/settings-appearance-dark.png`, fullPage: true })
    await other.close()
  })
})

// NFR-USA-07: the language, chosen once for every browser, or the browser's
test.describe('the language', () => {
  test.use({ baseURL: servers.actions, locale: 'de-DE' })
  test.afterEach(({ request }) => setAppearance(request, { language: null }))

  test("is the browser's until one is chosen, which every browser then speaks", async ({ page, browser, request }) => {
    await page.goto('/settings/language')
    const field = page.getByTestId('language')
    // A German browser gets German
    await expect(field.getByRole('combobox')).toHaveText('Browser-Standard (Deutsch)')
    await expect(page.locator('html')).toHaveAttribute('lang', 'de')
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Sprache')

    await field.getByRole('combobox').click()
    await page.getByRole('option', { name: 'English', exact: true }).click()

    await expect.poll(async () => ((await (await request.get('/api/v1/settings')).json()) as { language: string | null }).language).toBe('en')
    const other = await browser.newPage({ locale: 'ar-EG', baseURL: servers.actions })
    await other.goto('/settings/language')
    await expect(other.getByTestId('language').getByRole('combobox')).toHaveText('English')
    await expect(other.locator('html')).toHaveAttribute('lang', 'en')
    await expect(other.locator('html')).toHaveAttribute('dir', 'ltr')
    await other.close()
  })
})

test.describe("a password from the server's configuration", () => {
  test.use({ baseURL: servers.protected })

  // It's the one the server starts with, changed here as any other; not changed in this test, as the other tests
  // sign in with it
  test('can be changed and removed here', async ({ page }) => {
    await page.goto('/sign-in')
    await page.getByLabel('Password', { exact: true }).fill(servers.password)
    await page.getByRole('button', { name: 'Sign in' }).click()
    await expect(page).not.toHaveURL(/sign-in/)
    await page.goto('/settings/access')
    const section = page.getByTestId('password-state')
    await expect(section).toContainText('The server has a password.')
    await expect(page.getByRole('button', { name: 'Change password' })).toBeVisible()
    await expect(page.getByRole('button', { name: 'Remove password' })).toBeVisible()
  })
})

test.describe('on a phone, in dark', () => {
  test.use({ baseURL: servers.open, viewport: { width: 375, height: 812 }, colorScheme: 'dark' })

  for (const section of ['locations', 'locations/downloads', 'settings', 'settings/transfers', 'settings/plugins', 'settings/plugins/bittorrent', 'settings/plugin-sources', 'settings/accounts', 'settings/access', 'about']) {
    test(`${section} fits without scrolling sideways`, async ({ page }) => {
      await page.goto(`/${section}`)
      await expect(page.getByRole('heading', { level: 1 })).toBeVisible()
      await expect(page.locator('[aria-busy="true"]')).toHaveCount(0)
      await settled(page)
      await page.screenshot({ path: `${screenshots}/phone-${section.replace(/[/?]/g, '-')}-dark.png`, fullPage: true })
      expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(375)
    })
  }
})

// NFR-USA-07 and NFR-USA-08: Arabic, written right to left, for an Arabic browser while no language is chosen
test.describe('in Arabic', () => {
  test.use({ baseURL: servers.open, locale: 'ar-EG' })

  test('the UI speaks Arabic, right to left, its side bar on the right', async ({ page }) => {
    await page.goto('/transfers')
    await expect(page.locator('html')).toHaveAttribute('lang', 'ar')
    await expect(page.locator('html')).toHaveAttribute('dir', 'rtl')
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('عمليات النقل')
    const side = await page.getByRole('navigation', { name: 'الأقسام' }).boundingBox()
    expect(side!.x).toBeGreaterThan((page.viewportSize()!.width - side!.width) / 2)
    await page.goto('/settings/language')
    await expect(page.getByTestId('language').getByRole('combobox')).toHaveText('افتراضي المتصفح (\u2068العربية\u2069)')
  })
})

// Every page on a phone, in every language but English (whose are above): German's long words and Arabic's right to left
// both fit without scrolling sideways (NFR-USA-07, NFR-USA-08)
for (const [language, locale, dir] of [['arabic', 'ar-EG', 'rtl'], ['german', 'de-DE', 'ltr']] as const) {
  test.describe(`on a phone, in ${language}`, () => {
    test.use({ baseURL: servers.open, locale, viewport: { width: 375, height: 812 } })

    for (const section of ['transfers', 'locations', 'locations/downloads', 'locations/downloads/trash', 'settings', 'settings/transfers', 'settings/plugins', 'settings/plugin-sources', 'settings/accounts', 'settings/access', 'about']) {
      test(`${section} fits without scrolling sideways`, async ({ page }) => {
        await page.goto(`/${section}`)
        await expect(page.locator('html')).toHaveAttribute('dir', dir)
        await expect(page.getByRole('heading', { level: 1 })).toBeVisible()
        await expect(page.locator('[aria-busy="true"]')).toHaveCount(0)
        await settled(page)
        await page.screenshot({ path: `${screenshots}/${language}-phone-${section.replace(/[/?]/g, '-')}.png`, fullPage: true })
        expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(375)
      })
    }
  })
}
