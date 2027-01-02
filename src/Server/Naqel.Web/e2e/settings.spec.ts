import { expect, test, type APIRequestContext, type Locator, type Page } from '@playwright/test'
import { ensureLocations, screenshots, servers, setAppearance, settled } from './servers'

type Settings = { maxActiveTransfers: number; maxActiveTransfersPerHost: number; connectionsPerTransfer: number; maxBytesPerSecond: number; defaultDestination: string | null; startFollowUps: boolean; pluginSources: Source[] }
type Source = { name: string; address: string; enabled: boolean; builtIn: boolean }

const settingsOf = async (request: APIRequestContext) => (await (await request.get('/api/v1/settings')).json()) as Settings
const toast = (page: Page, text: string) => page.locator('[data-slot="title"]', { hasText: text })

// The settings are a page each, at its own address, chosen in a menu of their own beside the page, which on a narrow
// screen is a page itself
test.describe('the settings pages', () => {
  test.use({ baseURL: servers.open })
  const menu = (page: Page) => page.getByRole('navigation', { name: 'Settings' })
  const pages = ['Transfers', 'Plugins', 'Accounts', 'Access', 'Appearance', 'Language']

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
    await expect(atOnce).toHaveValue(String(before.maxActiveTransfers))
    await expect(section.getByRole('button', { name: 'Save' })).toBeDisabled()

    // A change made elsewhere shows while nothing is typed
    await request.put('/api/v1/settings', { data: { ...before, connectionsPerTransfer: 6 } })
    await expect(section.getByLabel('Connections per transfer')).toHaveValue('6')

    await atOnce.fill('5')
    await expect(section.getByLabel('Simultaneous transfers per site or server')).toHaveValue('')
    await section.getByLabel('Simultaneous transfers per site or server').fill('2')
    await section.getByLabel('Speed limit (KB/s)').fill('750')
    await section.getByRole('combobox', { name: 'Default location' }).click()
    await page.getByRole('option', { name: /e2e-out/ }).click()
    await section.getByRole('textbox', { name: 'Folder' }).fill('incoming')
    await expect(section.getByRole('switch', { name: 'Automatically open transferred torrent files' })).toBeChecked()
    await section.getByRole('switch', { name: 'Automatically open transferred torrent files' }).click()
    await expect(section.getByRole('switch', { name: 'Check files after saving' })).not.toBeChecked()
    await section.getByRole('switch', { name: 'Check files after saving' }).click()
    // A file that's there is kept, the new one beside it, unless the user says otherwise
    await expect(section.getByRole('radio', { name: 'Keep both' })).toBeChecked()
    await section.getByRole('radio', { name: 'Replace' }).check()
    await settled(page)
    await page.screenshot({ path: `${screenshots}/settings.png`, fullPage: true })
    await section.getByRole('button', { name: 'Save' }).click()
    await expect(toast(page, 'Settings saved')).toBeVisible()
    expect(await settingsOf(request)).toMatchObject({ maxActiveTransfers: 5, maxActiveTransfersPerHost: 2, connectionsPerTransfer: 6, maxBytesPerSecond: 750_000, defaultDestination: 'location://e2e-out/incoming/', writeMode: 'Overwrite', startFollowUps: false, checkSavedFiles: true })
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

  test('a link with a password says that it is saved, and never what it is', async ({ page, request }) => {
    const rule = { destination: 'https://me:secret@files.test/films/', types: ['Video'] }
    const saved = await request.put('/api/v1/settings', { data: { ...before, defaultDestination: 'https://me:secret@files.test/in/', rules: [rule], pluginSources: [...before.pluginSources, { name: 'Mine', address: 'https://me:secret@feed.test/index.json', enabled: false }] } })
    expect(saved.ok()).toBe(true)
    const marks = (within: Locator) => within.getByTestId('password-saved')

    await page.goto('/settings/transfers')
    await expect(page.getByRole('combobox', { name: 'Default location' })).toHaveText('https://files.test/in/')
    await expect(marks(page.getByTestId('transfers'))).toHaveText('Password saved')
    await expect(marks(page.getByTestId('rules'))).toHaveText('Password saved')
    await settled(page)
    await page.screenshot({ path: `${screenshots}/settings-passwords.png`, fullPage: true })
    await page.getByTestId('rules').getByRole('button', { name: /^Edit/ }).click()
    const dialog = page.getByRole('dialog')
    await expect(dialog.getByRole('combobox', { name: 'Save to' })).toHaveText('https://files.test/films/')
    await expect(marks(dialog)).toBeVisible()
    await settled(page)
    await page.screenshot({ path: `${screenshots}/settings-passwords-rule.png` })

    // Another address isn't the one it's for
    await page.goto('/settings/plugin-sources')
    const sources = page.getByTestId('sources')
    await expect(marks(sources)).toBeVisible()
    await settled(page)
    await page.screenshot({ path: `${screenshots}/settings-passwords-sources.png` })
    await sources.getByLabel('Address').last().fill('https://other.test/index.json')
    await expect(marks(sources)).toHaveCount(0)
  })

  test('the work folder says where it is and how much room it has, and another is tried before it is kept', async ({ page, request }) => {
    await page.goto('/settings/transfers')
    const section = page.getByTestId('work-folder')
    const now = section.getByTestId('work-folder-now')
    await expect(now).toContainText('/data/work')
    await expect(now).toContainText('0 B of 10 GB used')
    await expect(now).toContainText(/ free of /)
    await settled(page)
    await section.screenshot({ path: `${screenshots}/settings-work-folder.png` })

    await section.getByLabel('Path').fill('/nowhere')
    await section.getByRole('button', { name: 'Test' }).click()
    await expect(page.getByText("Work folder /nowhere doesn't exist", { exact: true })).toBeVisible()
    await section.getByRole('button', { name: 'Save' }).click()
    await expect(section.getByRole('alert')).toHaveText("Work folder /nowhere doesn't exist")

    // It's used only when required, as the server was started, until it's to be used for torrents and files too
    await expect(section.getByLabel('Usage')).toHaveText('When required')
    await section.getByLabel('Usage').click()
    await page.getByRole('option', { name: 'When space is available' }).click()

    // Another has no limit unless it's given one
    await section.getByLabel('Path').fill(servers.output)
    await expect(section.getByLabel('Size limit (GB)')).toHaveAttribute('placeholder', 'Unlimited')
    await section.getByLabel('Size limit (GB)').fill('2.5')
    await section.getByRole('button', { name: 'Test' }).click()
    await expect(toast(page, 'Work folder works')).toBeVisible()
    await section.getByRole('button', { name: 'Save' }).click()
    await expect(toast(page, 'Work folder saved')).toBeVisible()
    await expect(now).toContainText(servers.output)
    await expect(now).toContainText('0 B of 2.5 GB used')
    expect(await settingsOf(request)).toMatchObject({ workFolder: servers.output, workFolderLimit: 2_500_000_000, workFolderUse: 'WhenThereIsRoom' })
  })
})

// The language, chosen once for every browser, or the browser's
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
