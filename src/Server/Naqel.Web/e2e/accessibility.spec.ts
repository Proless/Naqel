import axe from 'axe-core'
import { expect, test, type Page } from '@playwright/test'
import { accountPage, answerAccountPage } from './account-page'
import { galleryJobs, manyJobs, speeds } from './jobs'
import { servers, settled } from './servers'

// NFR-USA-05: every page and each kind of dialog keeps to what axe can check of WCAG 2.2, levels A and AA, and to its best
// practices: names for controls and pictures, contrast, headings and landmarks, in light and dark, wide and on a phone.
// What it can't check, such as the order of the focus or what a screen reader says, is in the guides. It changes nothing on
// the server, which other tests share: what the pages show is served by intercepting the API.
test.use({ baseURL: servers.open, contextOptions: { reducedMotion: 'reduce' } })
test.describe.configure({ mode: 'parallel' })

const rules = ['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa', 'wcag22aa', 'best-practice']
const sizes = { wide: { width: 1440, height: 900 }, phone: { width: 390, height: 844 } }
// Each page wide and light, and on a phone and dark. The transfers in all four, as the frame around them is every page's;
// what text lies on what is checked for both schemes in tokens.test.ts
const looks = [['wide', 'light'], ['phone', 'dark']] as const
const allLooks = [...looks, ['wide', 'dark'], ['phone', 'light']] as const

const field = (key: string, title: string, more = {}) => ({ key, title, kind: 'Text', description: null, default: null, choices: [], choiceTitles: {}, choiceFacts: {}, multiple: false, visibleWhen: null, required: false, multiline: false, group: null, ...more })
const picture = { image: Buffer.from('<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 16 9"/>').toString('base64'), imageType: 'image/svg+xml' }
const quality = field('quality', 'Quality', { kind: 'Choice', choices: ['best', '720p'], choiceTitles: { best: 'Best' }, default: 'best' })
const video = { resolver: 'ytdlp', view: { title: 'Me at the zoo', ...picture, facts: [{ key: 'duration', title: 'Duration', kind: 'Duration', number: 79 }], refreshOn: [], blocks: [{ type: 'fields', fields: [quality] }] } }
const prompt = {
  id: 'q',
  asked: new Date().toISOString(),
  pluginId: null,
  request: {
    key: 'prompts.quality',
    title: 'Which quality?',
    arguments: {},
    jobId: null,
    view: { ...video.view, blocks: [...video.view.blocks, { type: 'fields', fields: [field('code', 'Code', { required: true })] }, { type: 'actions', actions: [{ key: 'download', title: 'Download', kind: 'Primary', url: null }] }] },
  },
}

const files = [
  { name: 'films', path: 'films', isFolder: true, uri: 'location://downloads/films/', size: null, modified: null },
  { name: 'report.pdf', path: 'report.pdf', isFolder: false, uri: 'location://downloads/report.pdf', size: 12e6, modified: new Date().toISOString() },
]
const trash = [{ id: 't', name: 'old.txt', path: 'notes/old.txt', isFolder: false, deleted: new Date().toISOString(), size: 900 }]

// What a page is opened with and does first; within is the part to look at, where the rest of the page is hidden for now
type Screen = { url: string; jobs?: unknown[]; prompts?: unknown[]; signedOut?: boolean; accountPage?: boolean; open?: (page: Page) => Promise<void>; within?: string; phoneOnly?: boolean; everyLook?: boolean }
const button = (name: string) => (page: Page) => page.getByRole('main').getByRole('button', { name, exact: true }).first().click()
const screens: Record<string, Screen> = {
  'the transfers': { url: '/transfers', everyLook: true },
  'several transfers selected': { url: '/transfers?group=completed', jobs: manyJobs(), open: (page) => page.getByRole('checkbox').nth(1).click() },
  'no transfers': { url: '/transfers', jobs: [] },
  "a transfer's details": { url: '/transfers', open: button('ubuntu-24.04.1-desktop-amd64.iso') },
  "a transfer's menu": { url: '/transfers', open: button('More for ubuntu-24.04.1-desktop-amd64.iso'), within: '[role="menu"]' },
  'removing transfers': { url: '/transfers', open: button('Remove all from list') },
  'a new transfer': { url: `/transfers?add=${encodeURIComponent('https://example.com/file.zip\nhttps://video.example.com/watch?v=one')}`, open: (page) => expect(page.getByTestId('new')).toContainText('Me at the zoo') },
  "a plugin's prompt": { url: '/transfers', prompts: [prompt], open: (page) => expect(page.getByRole('dialog')).toBeVisible() },
  "a plugin's page with some selected": { url: accountPage, accountPage: true, open: (page) => page.getByRole('main').getByRole('checkbox').nth(1).click() },
  "a plugin's button that asks first": {
    url: accountPage,
    accountPage: true,
    open: async (page) => {
      await page.getByRole('main').getByRole('checkbox').nth(1).click()
      await button('Delete from Real-Debrid')(page)
      await expect(page.getByRole('dialog')).toBeVisible()
    },
  },
  'the locations': { url: '/locations' },
  'a new location': { url: '/locations', open: button('New location') },
  "a location's files": { url: '/locations/downloads', open: (page) => expect(page.getByText('report.pdf')).toBeVisible() },
  "a location's trash": { url: '/locations/downloads/trash', open: (page) => expect(page.getByText('old.txt', { exact: true })).toBeVisible() },
  'the settings': { url: '/settings', phoneOnly: true },
  'the settings of transfers': { url: '/settings/transfers' },
  'a new rule': { url: '/settings/transfers', open: button('Add rule') },
  'the plugins': { url: '/settings/plugins' },
  "a plugin's settings": { url: '/settings/plugins/yt-dlp' },
  "a new entry of a plugin's list": { url: '/settings/plugins/webhook', open: button('Add Webhook') },
  'the plugin sources': { url: '/settings/plugin-sources' },
  'the accounts': { url: '/settings/accounts' },
  'the access': { url: '/settings/access' },
  'setting a password': { url: '/settings/access', open: button('Set password') },
  'the appearance': { url: '/settings/appearance' },
  'the language': { url: '/settings/language' },
  'about Naqel': { url: '/about' },
  'signing in': { url: '/sign-in', signedOut: true },
}

/** What axe finds wrong on the page as it is, each with the rule, the element and why. */
async function problems(page: Page, within?: string): Promise<string[]> {
  const { violations } = await page.evaluate(
    ([within, runOnly]) => (window as unknown as { axe: typeof axe }).axe.run(within ?? document, { runOnly, resultTypes: ['violations'] }),
    [within, rules] as const,
  )
  return violations.flatMap(({ id, nodes }) => nodes.map((node) => `${id}: ${node.target.join(' ')}: ${node.failureSummary?.replace(/\s+/g, ' ')}`))
}

for (const [name, screen] of Object.entries(screens)) {
  test(`${name}: nothing axe finds, in light and dark, wide and on a phone`, async ({ page }) => {
    await page.route('**/api/v1/jobs', (route) => route.fulfill({ json: screen.jobs ?? galleryJobs() }))
    await page.route('**/api/v1/jobs/speed', (route) => route.fulfill({ json: speeds() }))
    await page.route('**/api/v1/jobs/inspect', (route) => route.fulfill({ json: (route.request().postDataJSON() as { reference: string }).reference.includes('video') ? video : { resolver: 'naqel', view: null } }))
    await page.route('**/api/v1/locations/downloads/items*', (route) => route.fulfill({ json: files }))
    await page.route('**/api/v1/locations/downloads/trash', (route) => route.fulfill({ json: trash }))
    await page.route('**/api/v1/prompts', (route) => route.fulfill({ json: screen.prompts ?? [] }))
    if (screen.accountPage) await answerAccountPage(page)
    if (screen.signedOut) await page.route('**/api/v1/auth', (route) => route.fulfill({ json: { passwordSet: true, allowed: false, desktop: false, ui: { scheme: 'System', language: null } } }))

    await page.setViewportSize(screen.phoneOnly ? sizes.phone : sizes.wide)
    await page.goto(screen.url)
    await expect(page.getByRole('heading', { level: 1 })).toBeVisible()
    await expect(page.locator('[aria-busy="true"]')).toHaveCount(0)
    await screen.open?.(page)
    await page.evaluate(axe.source)

    const found: string[] = []
    for (const [size, scheme] of (screen.everyLook ? allLooks : looks).filter(([size]) => !screen.phoneOnly || size === 'phone')) {
      await page.setViewportSize(sizes[size])
      await page.emulateMedia({ colorScheme: scheme })
      await expect(page.locator('html')).toHaveClass(scheme === 'dark' ? /\bdark\b/ : /^(?!.*\bdark\b)/)
      await settled(page)
      // What's wrong stays wrong: a colour that's still changing with the scheme is right a moment later
      let wrong = await problems(page, screen.within)
      if (wrong.length > 0) {
        await page.waitForTimeout(300)
        wrong = await problems(page, screen.within)
      }
      found.push(...wrong.map((problem) => `${size}, ${scheme}: ${problem}`))
    }
    expect(found).toEqual([])
  })
}
