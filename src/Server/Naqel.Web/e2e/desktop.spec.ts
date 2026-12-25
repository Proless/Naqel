import { expect, test, type Page } from '@playwright/test'
import { takeAdded } from './jobs'
import { pluginPages, servers } from './servers'

// The desktop app serves the same UI to its window, on an API with no password or API keys; its answer about access
// says so, served here by intercepting it
test.use({ baseURL: servers.open })

const desktop = (page: Page, allowed: boolean) =>
  page.route('**/api/v1/auth', (route) => route.fulfill({ json: { passwordSet: false, allowed, desktop: true } }))

test("the desktop's window shows no password banner, password or API keys", async ({ page }) => {
  await desktop(page, true)
  await page.goto('/settings')
  await expect(page.getByRole('heading', { name: 'Settings', level: 1 })).toBeVisible()
  await expect(page.getByTestId('transfers')).toBeVisible()
  await expect(page.getByTestId('no-password')).toHaveCount(0)
  await expect(page.getByTestId('password')).toHaveCount(0)
  await expect(page.getByTestId('keys')).toHaveCount(0)
  await expect(page.getByRole('button', { name: 'Sign out' })).toHaveCount(0)
  // Nor a section for them, even by its address
  await expect(page.getByRole('navigation', { name: 'Sections' }).getByRole('link')).toHaveText([/^Transfers/, 'Search videos', 'Locations', 'Plugins', 'Accounts'])
  await page.goto('/access')
  await expect(page).toHaveURL(/\/transfers$/)

  // About says it's the desktop app, and lists the desktop app's libraries too
  await page.goto('/about')
  await expect(page.getByTestId('naqel')).toContainText('Desktop app')
  await expect(page.getByTestId('libraries')).toContainText('Avalonia')
})

test("outside the desktop's window, its page says to open Naqel from the window, and asks for no password", async ({ page }) => {
  await desktop(page, false)
  await page.goto('/transfers')
  await expect(page).toHaveURL(/\/sign-in/)
  await expect(page.getByRole('heading', { name: 'Open Naqel from the desktop app', level: 1 })).toBeVisible()
  await expect(page.getByLabel('Password', { exact: true })).toHaveCount(0)
})

// What the web view and the page give each other, as src/api/host.ts declares them for the page
declare global {
  interface Window {
    invokeCSharpAction?: (message: unknown) => void
    naqelHost?: { answer(id: number, result: unknown, error: string | null): void; links(links: string[]): void }
  }
}

// The desktop app, as the page sees it in the window: invokeCSharpAction takes the page's messages, and answers come
// back through window.naqelHost. What it was asked is kept for the test in window.hostMessages
async function fakeApp(page: Page, refuse = false): Promise<void> {
  await page.addInitScript((refused) => {
    const state = { startsWithSystem: false, opensTorrents: false }
    const messages: { id?: number; call: string; option?: 'startsWithSystem' | 'opensTorrents'; value?: boolean }[] = []
    ;(window as unknown as { hostMessages: typeof messages }).hostMessages = messages
    window.invokeCSharpAction = (sent) => {
      const message = sent as (typeof messages)[number]
      messages.push(message)
      const options = () => ({ canStartWithSystem: true, canOpenTorrents: true, ...state })
      const answer = (result: unknown, error: string | null = null) => setTimeout(() => window.naqelHost?.answer(message.id!, result, error), 50)
      if (message.call === 'pickFolder') answer({ path: '/home/sam/Downloads', uri: 'file:///home/sam/Downloads/' })
      else if (message.call === 'desktopOptions') answer(options())
      else if (message.call === 'setDesktopOption' && refused) answer(null, 'Access to the registry key is denied.')
      else if (message.call === 'setDesktopOption') {
        state[message.option!] = message.value!
        answer(options())
      }
    }
  }, refuse)
}
const sent = (page: Page) => page.evaluate(() => (window as unknown as { hostMessages: { call: string }[] }).hostMessages)
const handOver = (page: Page, links: string[]) => page.evaluate((list) => window.naqelHost?.links(list), links)

test('links the app hands over open in New, joining those there', async ({ page }) => {
  await desktop(page, true)
  await fakeApp(page)
  await page.goto('/settings')
  await expect.poll(async () => (await sent(page)).map((message) => message.call)).toContain('ready')

  await handOver(page, ['https://example.test/a.iso'])
  await expect(page).toHaveURL(/\/transfers/)
  const dialog = page.getByRole('dialog', { name: 'New transfer' })
  await expect(dialog.getByLabel('Links')).toHaveValue('https://example.test/a.iso')
  await handOver(page, ['magnet:?xt=urn:btih:abc'])
  await expect(dialog.getByLabel('Links')).toHaveValue('https://example.test/a.iso\nmagnet:?xt=urn:btih:abc')
})

test("what's chosen in one tab of New stays while the other shows, and goes once New is closed", async ({ page }) => {
  await desktop(page, true)
  await fakeApp(page)
  await page.goto('/transfers')
  await expect.poll(async () => (await sent(page)).map((message) => message.call)).toContain('ready')
  await page.getByRole('button', { name: /^New\b/ }).click()
  const dialog = page.getByRole('dialog', { name: 'New transfer' })
  await dialog.getByLabel('Links').fill('https://example.test/a.iso')
  await dialog.getByTestId('write-mode').click()
  await page.getByRole('option', { name: 'Replace' }).click()

  await dialog.getByRole('tab', { name: 'Files' }).click()
  await dialog.getByRole('combobox', { name: 'To' }).click()
  await page.getByRole('option', { name: 'Upload link…' }).click()
  await dialog.getByLabel('Link').fill('https://dav.example.test/files/')
  // It's for both
  await expect(dialog.getByTestId('write-mode')).toContainText('Replace')

  // Links handed over meanwhile join those there, and show
  await handOver(page, ['https://example.test/b.iso'])
  await expect(dialog.getByLabel('Links')).toHaveValue('https://example.test/a.iso\nhttps://example.test/b.iso')
  await expect(dialog.getByRole('button', { name: 'Add 2 downloads' })).toBeVisible()
  await dialog.getByRole('tab', { name: 'Files' }).click()
  await expect(dialog.getByLabel('Link')).toHaveValue('https://dav.example.test/files/')

  await dialog.getByRole('button', { name: 'Cancel' }).click()
  await expect(dialog).toHaveCount(0)
  await page.getByRole('button', { name: /^New\b/ }).click()
  await expect(dialog.getByLabel('Links')).toHaveValue('')
  await expect(dialog.getByTestId('write-mode')).toContainText('Keep both')
  await dialog.getByRole('tab', { name: 'Files' }).click()
  await expect(dialog.getByRole('combobox', { name: 'To' })).toContainText('Choose a location or a link')
})

test('New saves links to a folder picked on the computer', async ({ page }) => {
  await desktop(page, true)
  await fakeApp(page)
  const added = await takeAdded(page)
  await page.goto('/transfers')
  await page.getByRole('button', { name: /^New\b/ }).click()
  const dialog = page.getByRole('dialog', { name: 'New transfer' })
  await dialog.getByLabel('Links').fill('https://example.test/a.iso')
  await dialog.getByRole('combobox', { name: 'Save to' }).click()
  await page.getByRole('option', { name: 'Folder on this computer…' }).click()
  await expect(dialog.getByRole('combobox', { name: 'Save to' })).toContainText('/home/sam/Downloads')
  await dialog.getByRole('button', { name: 'Add download' }).click()
  await expect(dialog).toHaveCount(0)
  expect(added).toEqual([{ reference: 'https://example.test/a.iso', destination: 'file:///home/sam/Downloads/', writeMode: 'KeepBoth' }])
  expect((await sent(page)).filter((message) => message.call === 'pickFolder')).toHaveLength(1)
})

test("a folder location's path is picked on the computer", async ({ page }) => {
  await desktop(page, true)
  await fakeApp(page)
  await page.goto('/locations')
  await page.getByRole('button', { name: 'New location' }).click()
  const dialog = page.getByRole('dialog', { name: 'New location' })
  await dialog.getByRole('button', { name: 'Choose a folder…' }).click()
  await expect(dialog.getByLabel('Folder')).toHaveValue('/home/sam/Downloads')
})

test("this computer's options are switched in Settings, and what the system refuses says why", async ({ page }) => {
  await desktop(page, true)
  await fakeApp(page)
  await page.goto('/settings/desktop')
  await expect(page.getByRole('navigation', { name: 'Settings pages' }).getByRole('link')).toHaveText(['Transfers', 'Plugins', ...pluginPages, 'Appearance', 'Language', 'Desktop'])
  const computer = page.getByTestId('desktop')
  const start = computer.getByRole('switch', { name: 'Start with the system' })
  await expect(start).not.toBeChecked()
  await start.click()
  await expect(start).toBeChecked()
  await computer.getByRole('switch', { name: 'Open magnet links and torrent files with Naqel' }).click()
  expect((await sent(page)).filter((message) => message.call === 'setDesktopOption')).toEqual([
    { id: expect.any(Number), call: 'setDesktopOption', option: 'startsWithSystem', value: true },
    { id: expect.any(Number), call: 'setDesktopOption', option: 'opensTorrents', value: true },
  ])
})

test('what the system refuses says why, and the switch stays as the system has it', async ({ page }) => {
  await desktop(page, true)
  await fakeApp(page, true)
  await page.goto('/settings/desktop')
  const start = page.getByTestId('desktop').getByRole('switch', { name: 'Start with the system' })
  await start.click()
  await expect(page.getByText('Access to the registry key is denied.')).toBeVisible()
  await expect(start).not.toBeChecked()
})

test('a browser on a server has no app to ask', async ({ page }) => {
  // Nor a page for this computer's options, even by its address
  await page.goto('/settings/desktop')
  await expect(page).toHaveURL(/\/settings\/transfers$/)
  await expect(page.getByTestId('transfers')).toBeVisible()
  await expect(page.getByRole('navigation', { name: 'Settings pages' }).getByRole('link')).toHaveText(['Transfers', 'Plugins', ...pluginPages, 'Appearance', 'Language'])
  await page.goto('/transfers')
  await page.getByRole('button', { name: /^New\b/ }).click()
  // The server's own default location is chosen, and there's no folder of this computer to pick
  const saveTo = page.getByRole('dialog', { name: 'New transfer' }).getByRole('combobox', { name: 'Save to' })
  await expect(saveTo).toContainText('location://downloads/')
  await saveTo.click()
  await expect(page.getByRole('option', { name: /downloads/ })).toBeVisible()
  await expect(page.getByRole('option', { name: /folder on this computer/ })).toHaveCount(0)
})

test("links in a server's address, as the desktop app hands them over, fill in New once", async ({ page }) => {
  await page.goto(`/transfers?add=${encodeURIComponent('https://example.test/a.iso\nmagnet:?xt=urn:btih:abc&dn=b')}`)
  const dialog = page.getByRole('dialog', { name: 'New transfer' })
  await expect(dialog.getByLabel('Links')).toHaveValue('https://example.test/a.iso\nmagnet:?xt=urn:btih:abc&dn=b')
  // They go from the address, so reloading doesn't bring them back
  await expect(page).toHaveURL(/\/transfers$/)
  await page.reload()
  await expect(page.getByRole('heading', { name: 'Transfers', level: 1 })).toBeVisible()
  await expect(dialog).toHaveCount(0)
})
