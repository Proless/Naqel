import { expect, test, type Locator, type Page } from '@playwright/test'
import { galleryJobs, manyJobs } from './jobs'
import { itemIn, newOf } from './new'
import { screenshots, servers, settled } from './servers'

test.use({ baseURL: servers.open })
// They change nothing on their server
test.describe.configure({ mode: 'parallel' })

const box = async (element: Locator) => (await element.boundingBox())!
/** Whether an input's placeholder is seen whole. */
const hintFits = (input: Locator) =>
  input.evaluate((element: HTMLInputElement) => {
    const [style, context] = [getComputedStyle(element), document.createElement('canvas').getContext('2d')!]
    context.font = `${style.fontWeight} ${style.fontSize} ${style.fontFamily}`
    return context.measureText(element.placeholder).width <= element.getBoundingClientRect().width - parseFloat(style.paddingLeft) - parseFloat(style.paddingRight)
  })
/** Whether one is beside the other, sharing a line, rather than above or below it. */
async function beside(one: Locator, other: Locator): Promise<boolean> {
  const [a, b] = [await box(one), await box(other)]
  return a.y < b.y + b.height && b.y < a.y + a.height && (a.x + a.width <= b.x || b.x + b.width <= a.x)
}
const video = {
  resolver: 'ytdlp',
  view: {
    title: 'Me at the zoo',
    facts: [{ key: 'duration', title: 'Duration', kind: 'Duration', number: 79 }],
    blocks: [
      {
        type: 'fields',
        fields: [
          { key: 'quality', title: 'Quality', kind: 'Choice', choices: ['best', '720p'], choiceTitles: { best: 'Best' }, default: 'best' },
          { key: 'container', title: 'Save as', kind: 'Choice', choices: ['auto', 'mkv'], choiceTitles: { auto: 'Original' }, default: 'auto' },
        ],
      },
    ],
    refreshOn: [],
  },
}
async function openNew(page: Page): Promise<Locator> {
  await page.route('**/api/v1/jobs/inspect', (route) => route.fulfill({ json: video }))
  await page.goto(`/transfers?add=${encodeURIComponent('https://www.youtube.com/watch?v=one')}`)
  const card = itemIn(page)
  await expect(card).toContainText('Me at the zoo')
  await settled(page)
  return card
}

test('fields are beside each other where there is room', async ({ page }) => {
  // A setting's name is beside its control
  await page.goto('/settings/transfers')
  const settings = page.getByTestId('transfers')
  await expect(settings.getByLabel('Simultaneous transfers', { exact: true })).toBeVisible()
  expect(await beside(settings.getByText('Simultaneous transfers', { exact: true }), settings.getByLabel('Simultaneous transfers', { exact: true }))).toBe(true)

  // A dialog's fields are two beside each other, a password beside its user name
  await page.goto('/locations')
  await page.getByRole('main').getByRole('button', { name: 'New location' }).click()
  const location = page.getByRole('dialog', { name: 'New location' })
  await location.getByRole('combobox', { name: 'Kind' }).click()
  await page.getByRole('option', { name: 'WebDAV' }).click()
  expect(await beside(location.getByLabel('Name', { exact: true }), location.getByLabel('Short name'))).toBe(true)
  expect(await beside(location.getByLabel('User name'), location.getByLabel('Password', { exact: true }))).toBe(true)
  expect(await beside(location.getByLabel('URL'), location.getByLabel('User name'))).toBe(false)

  // New has where it's from beside where it goes, open or not, and a link's choices in a line
  await page.goto('/transfers')
  await expect(page.getByTestId('first-run')).toBeVisible()
  expect(await beside(page.getByLabel('From', { exact: true }), page.getByRole('combobox', { name: 'To', exact: true }))).toBe(true)
  const card = await openNew(page)
  const adding = newOf(page)
  expect(await beside(adding.getByLabel('From', { exact: true }), adding.getByRole('combobox', { name: 'To', exact: true }))).toBe(true)
  expect(await beside(card.getByRole('combobox', { name: 'Quality' }), card.getByRole('combobox', { name: 'Save as' }))).toBe(true)
  await page.screenshot({ path: `${screenshots}/new-one-link.png` })
})

// Every page on a phone: German's long words and Arabic's right to left both fit without scrolling sideways (NFR-USA-07, NFR-USA-08)
const pages = ['transfers', 'locations', 'locations/downloads', 'locations/downloads/trash', 'settings', 'settings/transfers', 'settings/plugins', 'settings/plugins/bittorrent', 'settings/plugin-sources', 'settings/accounts', 'settings/access', 'about']
for (const [language, locale, dir, colorScheme] of [['german', 'de-DE', 'ltr', 'light'], ['arabic', 'ar-EG', 'rtl', 'dark']] as const) {
  test.describe(`in ${language}`, () => {
    test.use({ locale, colorScheme, viewport: { width: 375, height: 812 } })

    test('no page is wider than a phone', async ({ page }) => {
      // It opens every page, one after another
      test.slow()
      await page.route('**/api/v1/jobs', (route) => route.fulfill({ json: galleryJobs() }))
      for (const path of pages) {
        await page.goto(`/${path}`)
        await expect(page.locator('html')).toHaveAttribute('dir', dir)
        await expect(page.getByRole('heading', { level: 1 })).toBeVisible()
        await expect(page.locator('[aria-busy="true"]')).toHaveCount(0)
        await settled(page)
        await page.screenshot({ path: `${screenshots}/phone-${language}-${path.replaceAll('/', '-')}.png`, fullPage: true })
        expect.soft(await page.evaluate(() => document.documentElement.scrollWidth), path).toBeLessThanOrEqual(375)
      }
    })
  })
}

// In German, whose words are the longest
test.describe('in the details of a transfer', () => {
  test.use({ locale: 'de-DE', viewport: { width: 1500, height: 900 } })

  test('fields and buttons keep their line whatever they say, and nothing covers a name or a hint', async ({ page }) => {
    const long = `${'Eine.sehr.lange.Serie.mit.vielen.Worten.'.repeat(3)}mkv`
    await page.route('**/api/v1/jobs', (route) => route.fulfill({ json: galleryJobs().map((job) => (job.progress.state === 'Paused' ? { ...job, progress: { ...job.progress, files: [{ ...job.progress.files[0]!, name: long }] } } : job)) }))
    // It comes from more links than its own, which are shown to choose from, over the details
    const direct = `https://s12.download.example.net/d/${'K3Q7ZP2A'.repeat(12)}/debian.iso`
    await page.route('**/api/v1/jobs/*/links', (route) => route.fulfill({ json: [{ path: '', name: 'debian.iso', links: [{ link: 'https://files.example.net/d/42', isDirect: false }, { link: direct, isDirect: true }] }] }))
    for (const width of [1500, 1100, 375]) {
      await page.setViewportSize({ width, height: 900 })
      await page.goto('/transfers')
      await page.locator('[data-state="Paused"] .name__button').first().click()
      const details = page.getByTestId('details')
      const [speed, connections] = [details.getByRole('spinbutton').first(), details.getByRole('spinbutton').last()]
      await expect(speed).toBeVisible()
      await settled(page)
      const from = page.getByLabel('Von', { exact: true })
      if (await from.isVisible()) expect(await hintFits(from), `${width}`).toBe(true)
      expect((await box(speed)).y, `${width}`).toBeCloseTo((await box(connections)).y, 0)
      expect(await beside(speed.locator('..'), connections.locator('..')), `${width}`).toBe(true)
      const [first, copy, remove] = [details.getByRole('button', { name: 'Fortsetzen' }), details.getByRole('button', { name: 'Link kopieren' }), details.getByRole('button', { name: 'Entfernen', exact: true })]
      expect((await box(first)).y, `${width}`).toBeCloseTo((await box(copy)).y, 0)
      expect((await box(first)).y, `${width}`).toBeCloseTo((await box(remove)).y, 0)
      await speed.scrollIntoViewIfNeeded()
      await page.screenshot({ path: `${screenshots}/details-german-${width}.png` })
      await remove.click()
      const asked = page.getByRole('dialog', { name: `${long} entfernen?` })
      await settled(page)
      const [title, close] = [await box(asked.getByRole('heading')), await box(asked.getByRole('button', { name: 'Schließen' }))]
      expect(title.x + title.width, `${width}`).toBeLessThanOrEqual(close.x)
      await asked.getByRole('button', { name: 'Abbrechen' }).click()
      await expect(asked).toHaveCount(0)
      await copy.click()
      const links = page.getByRole('dialog', { name: 'Link kopieren' })
      await expect(links.getByRole('listitem')).toHaveCount(3)
      await settled(page)
      expect(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBe(true)
      await page.screenshot({ path: `${screenshots}/links-german-${width}.png` })
      await links.getByRole('button', { name: direct }).click()
      await expect(page.locator('[data-slot="title"]', { hasText: 'Link kopiert' })).toBeVisible()
    }
  })
})

test.describe('on a phone', () => {
  test.use({ locale: 'de-DE', viewport: { width: 375, height: 760 } })

  test('fields are one below another, and nothing is wider than the screen', async ({ page }) => {
    const fits = () => page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)
    await page.goto('/settings/transfers')
    const settings = page.getByTestId('transfers')
    const [label, field] = [settings.locator('.field label').first(), settings.locator('.field input').first()]
    await expect(field).toBeVisible()
    expect((await box(label)).y).toBeLessThan((await box(field)).y)
    expect(await beside(label, field)).toBe(false)
    expect(await fits()).toBe(true)

    const card = await openNew(page)
    expect(await beside(newOf(page).getByRole('textbox').first(), newOf(page).getByTestId('new-to'))).toBe(false)
    expect(await fits()).toBe(true)
    await page.screenshot({ path: `${screenshots}/phone-new.png` })
    await card.scrollIntoViewIfNeeded()
    await page.screenshot({ path: `${screenshots}/phone-new-card.png` })
    await page.goto('/settings/access')
    expect(await fits()).toBe(true)

    // What opens over the page is over the bar at the bottom too
    await page.getByTestId('keys').getByRole('button').first().click()
    await expect(page.getByRole('dialog')).toBeVisible()
    await settled(page)
    expect(await page.evaluate(() => document.elementFromPoint(window.innerWidth / 2, window.innerHeight - 30)?.closest('nav') ?? null)).toBeNull()
  })

  test("a dialog's buttons and the group that's shown are in sight, however long the words", async ({ page }) => {
    const within = async (one: Locator, other: Locator) => {
      const [a, b] = [await box(one), await box(other)]
      return a.x >= b.x && a.x + a.width <= b.x + b.width
    }
    await page.goto('/settings/plugins/webhook')
    await page.getByTestId('entries-webhook').getByRole('button').first().click()
    const dialog = page.getByRole('dialog')
    await expect(dialog.getByTestId('plugin-entry')).toBeVisible()
    await settled(page)
    const buttons = dialog.getByRole('button')
    for (const button of await buttons.all()) expect(await within(button, dialog)).toBe(true)
    // Those that end it stay together
    expect(await beside(buttons.nth(-2), buttons.nth(-1))).toBe(true)

    await page.route('**/api/v1/jobs', (route) => route.fulfill({ json: manyJobs() }))
    await page.goto('/transfers?group=completed')
    await expect(page.getByRole('table')).toBeVisible()
    await settled(page)
    const groups = page.getByTestId('groups')
    await expect.poll(() => within(groups.locator('[aria-current]'), groups)).toBe(true)
  })
})
