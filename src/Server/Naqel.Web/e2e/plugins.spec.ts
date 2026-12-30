import { cp, readFile, writeFile } from 'node:fs/promises'
import { join } from 'node:path'
import { expect, test, type APIRequestContext, type Page } from '@playwright/test'
import { itemIn, newOf, pasteLinks } from './new'
import { feedOnly, screenshots, servers, settled } from './servers'

const torrents = 'Naqel.Plugin.BitTorrent'
const magnet = 'magnet:?xt=urn:btih:0123456789abcdef0123456789abcdef01234567&dn=e2e'
// A toast's title, not the copy its live region reads out
const toast = (page: Page, text: string) => page.locator('[data-slot="title"]', { hasText: text })

async function port(request: APIRequestContext): Promise<{ value: string | null; isSet: boolean }> {
  const settings = (await (await request.get(`/api/v1/plugins/${torrents}/settings`)).json()) as {
    definition: { key: string }
    value: string | null
    isSet: boolean
  }[]
  return settings.find((setting) => setting.definition.key === 'port')!
}

// Every server starts with the plugins that come with Naqel; this one is changed only here
test.describe.serial('on a server with the BitTorrent plugin', () => {
  test.use({ baseURL: servers.plugins })

  test("a plugin's settings are changed on its page in Settings, and cleared back to their default", async ({ page, request }) => {
    await page.goto('/settings/plugins')
    const row = page.getByTestId('plugins').locator(`[data-plugin="${torrents}"]`)
    await expect(row).toBeVisible()
    await expect(page.getByTestId('restart-needed')).toHaveCount(0)
    // WebDAV has nothing to set but its locations', so no page
    await expect(page.getByTestId('plugins').locator('[data-plugin="Naqel.Plugin.WebDav"]').getByRole('link', { name: 'Settings' })).toHaveCount(0)

    await row.getByRole('link', { name: 'Settings' }).click()
    await expect(page).toHaveURL(`/settings/plugins/bittorrent`)
    const panel = page.getByTestId('plugin-settings')
    await expect(page.getByRole('heading', { name: 'BitTorrent', level: 1 })).toBeVisible()
    const field = panel.getByLabel('Port', { exact: true })
    await expect(field).toBeVisible()
    await expect(page.getByRole('button', { name: 'Save settings' })).toBeDisabled()
    await field.fill('50123')
    await settled(page)
    await page.screenshot({ path: `${screenshots}/plugin-settings.png` })
    await page.getByRole('button', { name: 'Save settings' }).click()
    await expect(toast(page, 'settings saved')).toBeVisible()
    expect(await port(request)).toMatchObject({ value: '50123', isSet: true })

    await field.fill('')
    await page.getByRole('button', { name: 'Save settings' }).click()
    await expect.poll(async () => (await port(request)).isSet).toBe(false)
  })

  test('a plugin is turned off and on again at once', async ({ page, request }) => {
    await page.goto('/settings/plugins')
    const row = page.getByTestId('plugins').locator(`[data-plugin="${torrents}"]`)
    const use = row.getByRole('switch', { name: 'Enable BitTorrent' })

    await use.click()
    await expect(row).toContainText('Disabled')
    await expect(use).not.toBeChecked()
    await expect(row.getByRole('link', { name: 'Settings' })).toHaveCount(0)
    const off = (await (await request.get('/api/v1/plugins')).json()) as { id: string; status: string }[]
    expect(off.find((plugin) => plugin.id === torrents)?.status).toBe('Disabled')
    await settled(page)
    await page.screenshot({ path: `${screenshots}/plugins-turned-off.png`, fullPage: true })
    // Its page is gone from Settings while it's off
    await page.goto(`/settings/plugins/bittorrent`)
    await expect(page).toHaveURL('/settings/plugins')

    await use.click()
    await expect(use).toBeChecked()
    await expect(row).not.toContainText('Disabled')
    await expect(row.getByRole('link', { name: 'Settings' })).toBeVisible()
  })

  test('the catalog says what is installed, a plugin is removed at once after asking, and added again', async ({ page, request }) => {
    await feedOnly(request)
    await page.goto('/settings/plugins')
    // Add plugin opens the catalog, searched for everything; the plugins that come with Naqel are its first source, so
    // a removed one can come back without the internet
    await page.getByTestId('add-plugin').click()
    const adding = page.getByRole('dialog', { name: 'Add a plugin' })
    const found = adding.getByTestId('catalog').locator(`[data-package="${torrents}"]`)
    await expect(found).toContainText('Built-in')
    await expect(found.getByRole('button', { name: /^Installed / })).toBeDisabled()
    await expect(adding.getByTestId('catalog').getByRole('list', { name: 'Storage' }).locator('[data-package]')).toHaveCount(3)
    await settled(page)
    await page.screenshot({ path: `${screenshots}/add-a-plugin.png` })
    await adding.getByRole('button', { name: 'Done' }).click()
    await expect(adding).toHaveCount(0)

    const row = page.getByTestId('plugins').locator(`[data-plugin="${torrents}"]`)
    await row.getByRole('button', { name: /^More for / }).click()
    await page.getByRole('menuitem', { name: 'Remove' }).click()
    await page.getByRole('dialog', { name: /^Remove / }).getByRole('button', { name: 'Remove' }).click()
    await expect(row).toHaveCount(0)
    // The others that come with Naqel stay
    // Each in its category, in the same order everywhere, and no category without a plugin
    await expect(page.getByTestId('plugins').getByRole('heading')).toHaveText(['Media', 'File hosts', 'Storage', 'Notifications'])
    await expect(page.getByTestId('plugins').getByRole('region', { name: 'Storage' }).locator('[data-plugin]')).toHaveCount(3)
    const others = ['Naqel.Plugin.WebDav', 'Naqel.Plugin.Sftp', 'Naqel.Plugin.Smb', 'Naqel.Plugin.Ntfy', 'Naqel.Plugin.Gotify', 'Naqel.Plugin.Webhook', 'Naqel.Plugin.YtDlp', 'Naqel.Plugin.RealDebrid']
    await expect(page.getByTestId('plugins').locator('[data-plugin]')).toHaveCount(others.length)
    for (const other of others) await expect(page.getByTestId('plugins').locator(`[data-plugin="${other}"]`)).toBeVisible()
    await expect(page.getByTestId('restart-needed')).toHaveCount(0)

    await page.getByTestId('add-plugin').click()
    await found.getByRole('button', { name: /^Install / }).click()
    await expect(toast(page, 'installed')).toBeVisible()
    await expect(found.getByRole('button', { name: /^Installed / })).toBeDisabled()
    // The toast is at the top while a dialog is open, not over Done
    await settled(page)
    await page.screenshot({ path: `${screenshots}/toast-over-a-dialog.png` })
    await adding.getByRole('button', { name: 'Done' }).click()
    await expect(row.getByRole('switch', { name: 'Enable BitTorrent' })).toBeChecked()
    await expect(row.getByRole('link', { name: 'Settings' })).toBeVisible()
    await settled(page)
    await page.screenshot({ path: `${screenshots}/plugins.png`, fullPage: true })
  })

  test("a newer version the catalog has shows on its plugin's row, which updates to it", async ({ page }) => {
    // The server has no newer version of a plugin, so the catalog's answer is made up, and the update it offers fails
    await page.route('**/api/v1/plugins/updates', (route) =>
      route.fulfill({ json: [{ id: torrents, version: '9.0.0', title: 'BitTorrent', description: null, authors: 'Proless', source: '/app/plugins', compatible: true, official: true, owners: [], newPublisher: false }] }),
    )
    await page.goto('/settings/plugins')
    const row = page.getByTestId('plugins').locator(`[data-plugin="${torrents}"]`)
    const update = row.getByRole('button', { name: 'Update BitTorrent to 9.0.0' })
    await expect(update).toHaveText('Update to 9.0.0')
    await expect(page.getByTestId('plugins').locator('[data-plugin="Naqel.Plugin.WebDav"]').getByTestId('plugin-update')).toHaveCount(0)
    await settled(page)
    await page.screenshot({ path: `${screenshots}/plugin-update.png` })

    await update.click()
    await expect(toast(page, "Couldn't install BitTorrent")).toBeVisible()
  })

  test("a plugin of the user's own is installed from its folder or its package", async ({ page, request }, info) => {
    // One of Naqel's by another name, as a build's output folder has it
    const folder = info.outputPath('net10.0')
    await cp(servers.ownPlugin, folder, { recursive: true })
    const manifest = JSON.parse(await readFile(join(folder, 'plugin.json'), 'utf8')) as Record<string, string>
    await writeFile(join(folder, 'plugin.json'), JSON.stringify({ ...manifest, Id: 'My.Plugin', Name: 'My plugin', Version: '1.2.0' }))
    await page.goto('/settings/plugins')
    await page.getByTestId('add-plugin').click()
    const adding = page.getByRole('dialog', { name: 'Add a plugin' })
    await expect(adding.getByTestId('catalog')).toBeVisible()
    await settled(page)
    await page.screenshot({ path: `${screenshots}/own-plugin.png` })

    const refused = page.waitForEvent('filechooser')
    await adding.getByTestId('install-file').click()
    await (await refused).setFiles(join(folder, 'plugin.json'))
    await expect(toast(page, "Couldn't install the plugin")).toBeVisible()
    await expect(page.getByText("Can't install this plugin: it's neither a NuGet package nor a ZIP file").first()).toBeVisible()

    const chosen = page.waitForEvent('filechooser')
    await adding.getByTestId('install-folder').click()
    await (await chosen).setFiles(folder)
    await expect(toast(page, 'My plugin 1.2.0 installed')).toBeVisible()
    await adding.getByRole('button', { name: 'Done' }).click()
    const own = page.locator('[data-plugin="My.Plugin"]')
    await expect(own).toContainText('Local')
    await expect(own.getByRole('switch', { name: 'Enable My plugin' })).toBeChecked()
    expect((await request.delete('/api/v1/plugins/My.Plugin')).ok()).toBeTruthy()
  })

  test('a link nothing handles finds its plugin from New, which adds it once the plugin is installed', async ({ page, request }) => {
    await feedOnly(request)
    expect((await request.delete(`/api/v1/plugins/${torrents}`)).ok()).toBeTruthy()
    await page.goto('/transfers')
    await pasteLinks(page, magnet)
    const adding = newOf(page)
    await adding.getByRole('button', { name: 'Add transfer' }).click()
    await expect(itemIn(page, magnet).getByRole('alert')).toBeVisible()

    await adding.getByRole('button', { name: 'Find a plugin for magnet links' }).click()
    const finding = page.getByRole('dialog', { name: 'Find a plugin' })
    await expect(finding.getByLabel('Search plugins')).toHaveValue('magnet')
    const found = finding.getByTestId('catalog').locator(`[data-package="${torrents}"]`)
    await settled(page)
    await page.screenshot({ path: `${screenshots}/find-a-plugin.png` })
    await found.getByRole('button', { name: /^Install / }).click()
    await expect(toast(page, 'installed')).toBeVisible()
    await finding.getByRole('button', { name: 'Done' }).click()
    await expect(finding).toHaveCount(0)

    // The link stayed, to add again
    await adding.getByRole('button', { name: 'Add transfer' }).click()
    await expect(toast(page, 'Added a transfer')).toBeVisible()
    await expect(adding).toHaveCount(0)
    for (const job of (await (await request.get('/api/v1/jobs')).json()) as { id: string }[]) {
      await request.delete(`/api/v1/jobs/${job.id}`)
    }
  })
})
