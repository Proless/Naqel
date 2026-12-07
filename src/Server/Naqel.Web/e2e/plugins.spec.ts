import { expect, test, type APIRequestContext, type Page } from '@playwright/test'
import { feedOnly, screenshots, servers, settled } from './servers'

const http = 'Naqel.Http.Plugin'
// A toast's title, not the copy its live region reads out
const toast = (page: Page, text: string) => page.locator('[data-slot="title"]', { hasText: text })

async function userAgent(request: APIRequestContext): Promise<{ value: string | null; isSet: boolean }> {
  const settings = (await (await request.get(`/api/v1/plugins/${http}/settings`)).json()) as {
    definition: { key: string }
    value: string | null
    isSet: boolean
  }[]
  return settings.find((setting) => setting.definition.key === 'userAgent')!
}

// Every server starts with the HTTP plugin, which comes with Naqel; this one is changed only here
test.describe.serial('on a server with the HTTP plugin', () => {
  test.use({ baseURL: servers.plugins })

  test("a plugin's settings are changed, and cleared back to their default", async ({ page, request }) => {
    await page.goto('/plugins')
    const row = page.getByTestId('plugins').locator(`[data-plugin="${http}"]`)
    await expect(row).toBeVisible()
    await expect(page.getByTestId('restart-needed')).toHaveCount(0)

    await row.getByRole('button', { name: 'Settings' }).click()
    const panel = page.getByTestId('plugin-settings')
    const field = panel.getByLabel('User-Agent')
    await expect(field).toBeVisible()
    await expect(page.getByRole('button', { name: 'Save settings' })).toBeDisabled()
    await field.fill('Naqel-e2e/1.0')
    await settled(page)
    await page.screenshot({ path: `${screenshots}/plugin-settings.png` })
    await page.getByRole('button', { name: 'Save settings' }).click()
    await expect(toast(page, 'settings saved')).toBeVisible()
    expect(await userAgent(request)).toMatchObject({ value: 'Naqel-e2e/1.0', isSet: true })

    await field.fill('')
    await page.getByRole('button', { name: 'Save settings' }).click()
    await expect.poll(async () => (await userAgent(request)).isSet).toBe(false)
  })

  test('a plugin is turned off and on again at once', async ({ page, request }) => {
    await page.goto('/plugins')
    const row = page.getByTestId('plugins').locator(`[data-plugin="${http}"]`)
    const use = row.getByRole('switch', { name: 'Use HTTP' })

    await use.click()
    await expect(row).toContainText('Turned off')
    await expect(use).not.toBeChecked()
    await expect(row.getByRole('button', { name: 'Settings' })).toHaveCount(0)
    const off = (await (await request.get('/api/v1/plugins')).json()) as { id: string; status: string }[]
    expect(off.find((plugin) => plugin.id === http)?.status).toBe('Disabled')
    await settled(page)
    await page.screenshot({ path: `${screenshots}/plugins-turned-off.png`, fullPage: true })

    await use.click()
    await expect(use).toBeChecked()
    await expect(row).not.toContainText('Turned off')
    await expect(row.getByRole('button', { name: 'Settings' })).toBeVisible()
  })

  test('the catalog says what is installed, a plugin is removed at once after asking, and installed again', async ({ page, request }) => {
    await feedOnly(request)
    await page.goto('/plugins')
    await page.getByRole('button', { name: 'Search', exact: true }).click()
    // The plugins that come with Naqel are the catalog's first source, so a removed one can come back without the internet
    const found = page.getByTestId('catalog').locator(`[data-package="${http}"]`)
    await expect(found).toContainText('/app/plugins')
    await expect(found.getByRole('button', { name: /^Installed / })).toBeDisabled()

    const row = page.getByTestId('plugins').locator(`[data-plugin="${http}"]`)
    await row.getByRole('button', { name: /^More for / }).click()
    await page.getByRole('menuitem', { name: 'Remove' }).click()
    await page.getByRole('dialog', { name: /^Remove / }).getByRole('button', { name: 'Remove' }).click()
    await expect(row).toHaveCount(0)
    // BitTorrent, which comes with Naqel too, stays
    await expect(page.getByTestId('plugins').locator('[data-plugin]')).toHaveCount(1)
    await expect(page.getByTestId('plugins').locator('[data-plugin="Naqel.BitTorrent.Plugin"]')).toBeVisible()
    await expect(page.getByTestId('restart-needed')).toHaveCount(0)

    await found.getByRole('button', { name: /^Install / }).click()
    await expect(toast(page, 'is installed')).toBeVisible()
    await expect(row.getByRole('switch', { name: 'Use HTTP' })).toBeChecked()
    await expect(row.getByRole('button', { name: 'Settings' })).toBeVisible()
    await expect(found.getByRole('button', { name: /^Installed / })).toBeDisabled()
    await settled(page)
    await page.screenshot({ path: `${screenshots}/plugins.png`, fullPage: true })
  })

  test('a link nothing handles finds its plugin from New, which adds it once the plugin is installed', async ({ page, request }) => {
    await feedOnly(request)
    expect((await request.delete(`/api/v1/plugins/${http}`)).ok()).toBeTruthy()
    await page.goto('/transfers')
    await page.getByRole('button', { name: /^New\b/ }).click()
    const dialog = page.getByRole('dialog', { name: 'New transfer' })
    await dialog.getByLabel('Links').fill('https://example.test/a.iso')
    await dialog.getByRole('button', { name: 'Add download' }).click()
    await expect(dialog.getByRole('alert')).toContainText('https://example.test/a.iso')

    await dialog.getByRole('button', { name: 'Find a plugin for http links' }).click()
    const finding = page.getByRole('dialog', { name: 'Find a plugin' })
    await expect(finding.getByLabel('Search the catalog')).toHaveValue('http')
    const found = finding.getByTestId('catalog').locator(`[data-package="${http}"]`)
    await settled(page)
    await page.screenshot({ path: `${screenshots}/find-a-plugin.png` })
    await found.getByRole('button', { name: /^Install / }).click()
    await expect(toast(page, 'is installed')).toBeVisible()
    await finding.getByRole('button', { name: 'Done' }).click()
    await expect(finding).toHaveCount(0)

    // The link stayed, to add again
    await dialog.getByRole('button', { name: 'Add download' }).click()
    await expect(toast(page, 'Added a download')).toBeVisible()
    await expect(dialog).toHaveCount(0)
    for (const job of (await (await request.get('/api/v1/jobs')).json()) as { id: string }[]) {
      await request.delete(`/api/v1/jobs/${job.id}`)
    }
  })
})
