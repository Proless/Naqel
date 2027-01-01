import { readFileSync } from 'node:fs'
import { expect, test, type Page } from '@playwright/test'
import { takeAdded } from './transfers'
import { itemsIn, newOf, pasteLinks, sendTo } from './new'
import { servers } from './servers'

// The desktop app serves the same UI to its window, on an API with no password or API keys; its answer about access
// says so, served here by intercepting it
test.use({ baseURL: servers.open })

const desktop = (page: Page, allowed: boolean) =>
  page.route('**/api/v1/auth', (route) => route.fulfill({ json: { passwordSet: false, allowed, desktop: true } }))

test("the desktop's window shows no password banner, password or API keys", async ({ page }) => {
  await desktop(page, true)
  await page.goto('/settings')
  await expect(page.getByTestId('transfers')).toBeVisible()
  await expect(page.getByTestId('no-password')).toHaveCount(0)
  await expect(page.getByTestId('password')).toHaveCount(0)
  await expect(page.getByTestId('keys')).toHaveCount(0)
  await expect(page.getByRole('button', { name: 'Sign out' })).toHaveCount(0)
  // Nor a page for them, even by its address
  await expect(page.getByRole('navigation', { name: 'Settings' }).getByRole('link')).toHaveText(['Transfers', 'Plugins', 'Accounts', 'Appearance', 'Language'])
  await page.goto('/settings/access')
  await expect(page).toHaveURL(/\/settings\/transfers$/)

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
      else if (message.call === 'pickFiles') answer([{ name: 'report.pdf', uri: 'file:///home/sam/report.pdf' }])
      else if (message.call === 'desktopOptions') answer(options())
      else if (message.call === 'offersSettings') answer(true)
      else if (message.call === 'useOnlyServers' || message.call === 'showSettings') answer(null)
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

test("what's chosen in New stays as files of the computer and links handed over join it, and goes once it's closed", async ({ page }) => {
  await desktop(page, true)
  await fakeApp(page)
  await page.goto('/settings')
  await expect.poll(async () => (await sent(page)).map((message) => message.call)).toContain('ready')
  const adding = newOf(page)
  // Links the app hands over open New, whatever page is open
  await handOver(page, ['https://example.test/a.iso'])
  await expect(page).toHaveURL(/\/transfers/)
  await expect.poll(itemsIn(page)).toEqual(['https://example.test/a.iso'])
  await adding.getByTestId('write-mode').click()
  await page.getByRole('option', { name: 'Replace' }).click()
  await sendTo(page, 'Link…')
  await adding.getByLabel('Link', { exact: true }).fill('https://dav.example.test/files/')

  await adding.getByRole('button', { name: 'Choose files' }).click()
  await page.getByRole('menuitem', { name: 'Files from this computer…' }).click()
  await expect.poll(itemsIn(page)).toEqual(['https://example.test/a.iso', 'file:///home/sam/report.pdf'])
  await handOver(page, ['https://example.test/b.iso'])
  await expect.poll(itemsIn(page)).toEqual(['https://example.test/a.iso', 'file:///home/sam/report.pdf', 'https://example.test/b.iso'])
  await expect(adding.getByRole('button', { name: 'Add 3 transfers' })).toBeVisible()
  await expect(adding.getByLabel('Link', { exact: true })).toHaveValue('https://dav.example.test/files/')
  await expect(adding.getByTestId('write-mode')).toContainText('Replace')

  await adding.getByRole('button', { name: 'Cancel' }).click()
  await expect(adding).toHaveCount(0)
  await page.getByTestId('new-transfer').click()
  await expect.poll(itemsIn(page)).toEqual([])
  await expect(adding.getByTestId('write-mode')).toContainText('Keep both')
  await expect(adding.getByRole('combobox', { name: 'To', exact: true })).toContainText('files')
})

test("New saves links to a folder picked on the computer, and a folder location's path is picked there too", async ({ page }) => {
  await desktop(page, true)
  await fakeApp(page)
  const added = await takeAdded(page)
  await page.goto('/transfers')
  await pasteLinks(page, 'https://example.test/a.iso')
  await sendTo(page, 'Folder on this computer…')
  await expect(newOf(page).getByRole('combobox', { name: 'To', exact: true })).toContainText('/home/sam/Downloads')
  await newOf(page).getByRole('button', { name: 'Add transfer' }).click()
  await expect(newOf(page)).toHaveCount(0)
  expect(added).toEqual([{ source: 'https://example.test/a.iso', destination: 'file:///home/sam/Downloads/', writeMode: 'KeepBoth' }])
  expect((await sent(page)).filter((message) => message.call === 'pickFolder')).toHaveLength(1)

  await page.goto('/locations')
  await page.getByRole('main').getByRole('button', { name: 'New location' }).click()
  const dialog = page.getByRole('dialog', { name: 'New location' })
  await dialog.getByRole('button', { name: 'Choose a folder…' }).click()
  await expect(dialog.getByLabel('Folder')).toHaveValue('/home/sam/Downloads')
})

test("this computer's options are switched in Settings", async ({ page }) => {
  await desktop(page, true)
  await fakeApp(page)
  await page.goto('/settings/desktop')
  await expect(page.getByRole('navigation', { name: 'Settings' }).getByRole('link')).toHaveText(['Transfers', 'Plugins', 'Accounts', 'Appearance', 'Language', 'Desktop'])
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

test('using only servers is asked about, and then the app restarts', async ({ page }) => {
  await desktop(page, true)
  await fakeApp(page)
  await page.goto('/settings/desktop')
  const computer = page.getByTestId('desktop')
  await computer.getByRole('radio', { name: 'Only my servers' }).click()
  const dialog = page.getByRole('dialog', { name: 'Use only your servers?' })
  await dialog.getByRole('button', { name: 'Cancel' }).click()
  await expect(computer.getByRole('radio', { name: 'This computer and my servers' })).toBeChecked()
  expect((await sent(page)).map((message) => message.call)).not.toContain('useOnlyServers')
  await computer.getByRole('radio', { name: 'Only my servers' }).click()
  await dialog.getByRole('button', { name: 'Restart Naqel' }).click()
  await expect.poll(async () => (await sent(page)).map((message) => message.call)).toContain('useOnlyServers')
})

test("a server's page in the app's window has the app open its own settings, and stays where it is", async ({ page }) => {
  await fakeApp(page)
  await page.goto('/settings/language')
  await page.getByRole('navigation', { name: 'Settings' }).getByRole('link', { name: 'Desktop' }).click()
  await expect.poll(async () => (await sent(page)).map((message) => message.call)).toContain('showSettings')
  await expect(page).toHaveURL(/\/settings\/language$/)
  expect((await sent(page)).map((message) => message.call)).not.toContain('desktopOptions')
})

test("links in a server's address, as the desktop app hands them over, fill in New once", async ({ page }) => {
  await page.goto(`/transfers?add=${encodeURIComponent('https://example.test/a.iso\nmagnet:?xt=urn:btih:abc&dn=b')}`)
  await expect.poll(itemsIn(page)).toEqual(['https://example.test/a.iso', 'magnet:?xt=urn:btih:abc&dn=b'])
  // They go from the address, so reloading doesn't bring them back
  await expect(page).toHaveURL(/\/transfers$/)
  await page.reload()
  await expect(page.getByRole('heading', { name: 'Transfers', level: 1 })).toBeVisible()
  await expect(newOf(page)).toHaveCount(0)
})

// The script the app runs in each page, from its C# file, which e2e-web.sh gives the tests
const appPage = readFileSync(process.env.NAQEL_APP_PAGE ?? '../../Desktop/Naqel.Desktop/Host/AppPage.cs', 'utf8').split('"""')[1]!

test("in the app's window the page behaves as an app's, not as a browser's", async ({ page }) => {
  await desktop(page, true)
  await page.goto('/settings')
  await expect(page.getByTestId('transfers')).toBeVisible()
  await page.evaluate(appPage)
  const result = await page.evaluate(() => {
    const field = document.body.appendChild(document.createElement('input'))
    const link = document.querySelector('a')!
    const prevented = (target: Element, event: Event) => !target.dispatchEvent(event)
    const menu = (target: Element) => prevented(target, new MouseEvent('contextmenu', { bubbles: true, cancelable: true }))
    const key = (name: string, shiftKey = false) => prevented(field, new KeyboardEvent('keydown', { key: name, ctrlKey: true, shiftKey, bubbles: true, cancelable: true }))
    return {
      menus: [menu(link), menu(field)],
      browsers: [key('r'), key('p'), key('+'), key('I', true)],
      fields: [key('c'), key('v'), key('x'), key('a'), key('z')],
      cursors: [getComputedStyle(link).cursor, getComputedStyle(field).cursor],
      selecting: getComputedStyle(field).userSelect,
    }
  })
  expect(result).toEqual({
    menus: [true, false],
    browsers: [true, true, true, true],
    fields: [false, false, false, false, false],
    cursors: ['default', 'text'],
    selecting: 'text',
  })
})
