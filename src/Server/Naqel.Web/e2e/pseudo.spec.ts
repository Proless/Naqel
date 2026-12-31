import { expect, test, type APIRequestContext } from '@playwright/test'
import { appLibraries, desktopLibraries, webLibraries } from '../src/lib/about'
import { accountPage, accountView, answerAccountPage } from './account-page'
import { galleryTransfers } from './transfers'
import { servers, setAppearance } from './servers'

// Every word the UI shows comes from the catalog. Pseudo-localized, each message shows between
// ⟦ and ⟧, so any text outside them is either the server's data, which isn't translated, or a word the code wrote
// itself, which this finds.
test.use({ baseURL: servers.open })

// What the server says itself, and names Naqel never translates
async function untranslated(request: APIRequestContext): Promise<string[]> {
  const get = async (path: string) => (await (await request.get(path)).json()) as unknown
  const strings = (value: unknown): string[] =>
    typeof value === 'string' ? [value] : Array.isArray(value) ? value.flatMap(strings) : value && typeof value === 'object' ? Object.values(value).flatMap(strings) : []
  const data = await Promise.all(['/api/v1/locations', '/api/v1/locations/downloads/details', '/api/v1/settings/work-folder', '/api/v1/storage-kinds', '/api/v1/plugins', '/api/v1/plugins/Naqel.Plugin.BitTorrent/settings', '/api/v1/engines', '/api/v1/resolvers', '/api/v1/accounts', '/api/v1/accounts/services', '/api/info'].map(get))
  const libraries = [...webLibraries, ...appLibraries, ...desktopLibraries].flatMap((library) => [library.name, library.licence])
  return [...data.flatMap(strings), ...strings(accountView()), ...galleryTransfers().flatMap(strings), ...libraries]
}

// Whether text is the server's data as the UI shows it: whole, a link's host, a long name's start or end, which are
// apart so the end always shows, a location and the folder in it, or a time Intl wrote in the UI's language
function shown(text: string, data: Set<string>): boolean {
  if (data.has(text)) return true
  const values = [...data]
  if (values.some((value) => value.length > 2 && text.includes(value))) return true
  if (values.some((value) => URL.canParse(value) && new URL(value).host === text)) return true
  if (values.some((value) => value.startsWith(text) || value.endsWith(text) || value.startsWith(`location://${text.replaceAll(' / ', '/')}/`))) return true
  if (/^[A-Z][a-z]{2} \d{1,2}, \d{4}, \d{1,2}:\d{2}\s[AP]M$/.test(text)) return true
  return /^(now|(in )?\d+ (seconds?|minutes?|hours?|days?)( ago)?|yesterday|tomorrow)$/.test(text)
}

test('every word on every page comes from the catalog', async ({ page, request }) => {
  // It opens every page, one after another
  test.slow()
  const data = new Set((await untranslated(request)).map((text) => text.trim()).filter(Boolean))
  await page.addInitScript(() => localStorage.setItem('naqel-pseudo', 'on'))
  await page.route('**/api/v1/transfers', (route) => route.fulfill({ json: galleryTransfers() }))
  await answerAccountPage(page)
  const found: string[] = []
  for (const path of ['/choose-plugins', '/transfers', '/locations', '/locations/downloads', '/locations/downloads/trash', '/settings/transfers', '/settings/plugins', '/settings/plugins/bittorrent', '/settings/plugin-sources', '/settings/accounts', '/settings/access', '/settings/appearance', '/settings/language', '/about', accountPage]) {
    await page.goto(path)
    await expect(page.getByRole('heading', { level: 1 })).toBeVisible()
    await expect(page.locator('body')).toContainText('⟦')
    await expect(page.locator('[aria-busy="true"]')).toHaveCount(0)
    const texts = await page.evaluate(() => {
      const walker = document.createTreeWalker(document.body, NodeFilter.SHOW_TEXT)
      const seen: string[] = []
      for (let node = walker.nextNode(); node; node = walker.nextNode()) {
        const element = node.parentElement
        if (!element || element.closest('script, style, [aria-hidden="true"], .sr-only')) continue
        const style = getComputedStyle(element)
        if (style.display === 'none' || style.visibility === 'hidden') continue
        seen.push(node.textContent ?? '')
      }
      return seen
    })
    for (const text of texts) {
      // What's left once the catalog's words are taken out, innermost first, as a size in a message is one too
      let rest = text
      while (/⟦[^⟦⟧]*⟧/.test(rest)) rest = rest.replace(/⟦[^⟦⟧]*⟧/g, ' ')
      for (const part of rest.split(/\s+·\s+|\s*·\s*/).map((each) => each.trim())) {
        if (!/[A-Za-z]{2}/.test(part)) continue
        if (shown(part, data)) continue
        found.push(`${path}: ${part}`)
      }
    }
  }
  expect([...new Set(found)]).toEqual([])
})

test.afterEach(({ request }) => setAppearance(request, { scheme: 'System' }))
