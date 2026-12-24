import { expect, test, type Locator, type Page } from '@playwright/test'
import { screenshots, servers, settled } from './servers'

test.use({ baseURL: servers.open })

const box = async (element: Locator) => (await element.boundingBox())!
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
          { key: 'container', title: 'Save as', kind: 'Choice', choices: ['auto', 'mkv'], choiceTitles: { auto: 'As it comes' }, default: 'auto' },
        ],
      },
    ],
    refreshOn: [],
  },
}
async function openNew(page: Page): Promise<Locator> {
  await page.route('**/api/v1/jobs/inspect', (route) => route.fulfill({ json: video }))
  await page.goto(`/transfers?add=${encodeURIComponent('https://www.youtube.com/watch?v=one')}`)
  const card = page.locator('[data-link]')
  await expect(card).toContainText('Me at the zoo')
  await settled(page)
  return card
}

test('fields are beside each other where there is room', async ({ page }) => {
  // A setting's name is beside its control, and a section's title beside what it holds
  await page.goto('/settings/transfers')
  const settings = page.getByTestId('transfers')
  await expect(settings.getByLabel('Simultaneous transfers', { exact: true })).toBeVisible()
  expect(await beside(settings.getByText('Simultaneous transfers', { exact: true }), settings.getByLabel('Simultaneous transfers', { exact: true }))).toBe(true)
  await page.goto('/access')
  expect(await beside(page.getByRole('heading', { name: 'API keys' }), page.getByRole('button', { name: 'New API key' }))).toBe(false)
  expect((await box(page.getByTestId('keys').locator('.part-section-card'))).x).toBeGreaterThan((await box(page.getByRole('heading', { name: 'API keys' }))).x + 200)

  // A dialog's fields are two beside each other, a password beside its user name
  await page.goto('/locations')
  await page.getByRole('button', { name: 'New location' }).first().click()
  const location = page.getByRole('dialog', { name: 'New location' })
  await location.getByRole('combobox', { name: 'Kind' }).click()
  await page.getByRole('option', { name: 'WebDAV' }).click()
  expect(await beside(location.getByLabel('Name', { exact: true }), location.getByRole('combobox', { name: 'Kind' }))).toBe(true)
  expect(await beside(location.getByLabel('User name'), location.getByLabel('Password', { exact: true }))).toBe(true)
  expect(await beside(location.getByLabel('URL'), location.getByLabel('User name'))).toBe(false)

  // New has the links beside where they go, and a link's choices in a line
  const card = await openNew(page)
  const adding = page.getByRole('dialog', { name: 'New transfer' })
  expect(await beside(adding.getByLabel('Links'), adding.getByRole('combobox', { name: 'Save to' }))).toBe(true)
  expect(await beside(card.getByRole('combobox', { name: 'Quality' }), card.getByRole('combobox', { name: 'Save as' }))).toBe(true)
  await page.screenshot({ path: `${screenshots}/new-one-link.png` })
})

for (const [name, locale, colorScheme] of [['german', 'de-DE', 'light'], ['arabic', 'ar', 'dark']] as const) {
  test.describe(`on a phone, in ${name}`, () => {
    test.use({ locale, colorScheme, viewport: { width: 375, height: 760 } })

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
      expect(await beside(page.getByRole('dialog').getByRole('textbox').first(), page.getByRole('dialog').getByRole('combobox').first())).toBe(false)
      expect(await fits()).toBe(true)
      await page.screenshot({ path: `${screenshots}/phone-new-${name}.png` })
      await card.scrollIntoViewIfNeeded()
      await page.screenshot({ path: `${screenshots}/phone-new-card-${name}.png` })
      await page.goto('/access')
      expect(await fits()).toBe(true)
    })
  })
}
