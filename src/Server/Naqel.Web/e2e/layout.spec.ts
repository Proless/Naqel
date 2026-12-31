import { expect, test } from '@playwright/test'
import { accountPage, answerAccountPage } from './account-page'
import { galleryTransfers } from './transfers'
import { screenshots, servers, settled } from './servers'

test.use({ baseURL: servers.open })
// They change nothing on their server
test.describe.configure({ mode: 'parallel' })

// Every page on a phone: German's long words and Arabic's right to left both fit without scrolling sideways
const pages = ['transfers', 'locations', 'locations/downloads', 'locations/downloads/trash', 'settings', 'settings/transfers', 'settings/plugins', 'settings/plugins/bittorrent', 'settings/plugin-sources', 'settings/accounts', 'settings/access', 'about', accountPage.slice(1)]
for (const [language, locale, dir, colorScheme] of [['german', 'de-DE', 'ltr', 'light'], ['arabic', 'ar-EG', 'rtl', 'dark']] as const) {
  test.describe(`in ${language}`, () => {
    test.use({ locale, colorScheme, viewport: { width: 375, height: 812 } })

    test('no page is wider than a phone', async ({ page }) => {
      // It opens every page, one after another
      test.slow()
      await page.route('**/api/v1/transfers', (route) => route.fulfill({ json: galleryTransfers() }))
      await answerAccountPage(page)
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
