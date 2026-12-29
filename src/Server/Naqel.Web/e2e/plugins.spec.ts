import { mkdir, writeFile } from 'node:fs/promises'
import { join } from 'node:path'
import { expect, test, type APIRequestContext, type Page } from '@playwright/test'
import { itemIn, newOf, pasteLinks } from './new'
import { feedOnly, screenshots, servers, settled } from './servers'

const http = 'Naqel.Plugin.Http'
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

  test("a plugin's settings are changed on its page in Settings, and cleared back to their default", async ({ page, request }) => {
    await page.goto('/settings/plugins')
    const row = page.getByTestId('plugins').locator(`[data-plugin="${http}"]`)
    await expect(row).toBeVisible()
    await expect(page.getByTestId('restart-needed')).toHaveCount(0)
    // WebDAV has nothing to set but its locations', so no page
    await expect(page.getByTestId('plugins').locator('[data-plugin="Naqel.Plugin.WebDav"]').getByRole('link', { name: 'Settings' })).toHaveCount(0)

    await row.getByRole('link', { name: 'Settings' }).click()
    await expect(page).toHaveURL(`/settings/plugins/http`)
    const panel = page.getByTestId('plugin-settings')
    await expect(page.getByRole('heading', { name: 'HTTP', level: 1 })).toBeVisible()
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

  test("a plugin's settings in several groups are saved together, all at once", async ({ page, request }) => {
    const bitTorrent = 'Naqel.Plugin.BitTorrent'
    const values = async () =>
      Object.fromEntries(
        ((await (await request.get(`/api/v1/plugins/${bitTorrent}/settings`)).json()) as { definition: { key: string }; value: string; isSet: boolean }[])
          .filter((setting) => setting.isSet)
          .map((setting) => [setting.definition.key, setting.value]),
      )
    await page.goto(`/settings/plugins/bittorrent`)
    const panel = page.getByTestId('plugin-settings')
    await panel.getByRole('region', { name: 'Seeding' }).getByLabel('Seeding ratio').fill('2')
    await panel.getByRole('region', { name: 'Network' }).getByLabel('Local peer discovery').click()
    await page.getByRole('button', { name: 'Save settings' }).click()
    await expect(toast(page, 'settings saved')).toBeVisible()
    expect(await values()).toEqual({ seedRatio: '2', localPeerDiscovery: 'false' })
    // Saved, nothing is changed any more
    await expect(page.getByRole('button', { name: 'Save settings' })).toBeDisabled()

    // Back as it was: cleared to its default, and turned on again
    await panel.getByLabel('Seeding ratio').fill('')
    await panel.getByLabel('Local peer discovery').click()
    await page.getByRole('button', { name: 'Save settings' }).click()
    await expect.poll(values).toEqual({ localPeerDiscovery: 'true' })
  })

  test('a plugin is turned off and on again at once', async ({ page, request }) => {
    await page.goto('/settings/plugins')
    const row = page.getByTestId('plugins').locator(`[data-plugin="${http}"]`)
    const use = row.getByRole('switch', { name: 'Enable HTTP' })

    await use.click()
    await expect(row).toContainText('Disabled')
    await expect(use).not.toBeChecked()
    await expect(row.getByRole('link', { name: 'Settings' })).toHaveCount(0)
    const off = (await (await request.get('/api/v1/plugins')).json()) as { id: string; status: string }[]
    expect(off.find((plugin) => plugin.id === http)?.status).toBe('Disabled')
    await settled(page)
    await page.screenshot({ path: `${screenshots}/plugins-turned-off.png`, fullPage: true })
    // Its page is gone from Settings while it's off
    await page.goto(`/settings/plugins/http`)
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
    const found = adding.getByTestId('catalog').locator(`[data-package="${http}"]`)
    await expect(found).toContainText('Built-in')
    await expect(found.getByRole('button', { name: /^Installed / })).toBeDisabled()
    await expect(adding.getByTestId('catalog').getByRole('list', { name: 'Protocols' }).locator('[data-package]')).toHaveCount(2)
    await settled(page)
    await page.screenshot({ path: `${screenshots}/add-a-plugin.png` })
    await adding.getByRole('button', { name: 'Done' }).click()
    await expect(adding).toHaveCount(0)

    const row = page.getByTestId('plugins').locator(`[data-plugin="${http}"]`)
    await row.getByRole('button', { name: /^More for / }).click()
    await page.getByRole('menuitem', { name: 'Remove' }).click()
    await page.getByRole('dialog', { name: /^Remove / }).getByRole('button', { name: 'Remove' }).click()
    await expect(row).toHaveCount(0)
    // The others that come with Naqel stay
    // Each in its category, in the same order everywhere, and no category without a plugin
    await expect(page.getByTestId('plugins').getByRole('heading')).toHaveText(['Protocols', 'Media', 'File hosts', 'Storage', 'Notifications'])
    await expect(page.getByTestId('plugins').getByRole('region', { name: 'Storage' }).locator('[data-plugin]')).toHaveCount(3)
    const others = ['Naqel.Plugin.BitTorrent', 'Naqel.Plugin.WebDav', 'Naqel.Plugin.Sftp', 'Naqel.Plugin.Smb', 'Naqel.Plugin.Ntfy', 'Naqel.Plugin.Gotify', 'Naqel.Plugin.Webhook', 'Naqel.Plugin.YtDlp', 'Naqel.Plugin.RealDebrid']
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
    await expect(row.getByRole('switch', { name: 'Enable HTTP' })).toBeChecked()
    await expect(row.getByRole('link', { name: 'Settings' })).toBeVisible()
    await settled(page)
    await page.screenshot({ path: `${screenshots}/plugins.png`, fullPage: true })
  })

  test("a newer version the catalog has shows on its plugin's row, which updates to it", async ({ page }) => {
    // The server has no newer version of a plugin, so the catalog's answer is made up, and the update it offers fails
    await page.route('**/api/v1/plugins/updates', (route) =>
      route.fulfill({ json: [{ id: http, version: '9.0.0', title: 'HTTP', description: null, authors: 'Proless', source: '/app/plugins', compatible: true, official: true, owners: [], newPublisher: false }] }),
    )
    await page.goto('/settings/plugins')
    const row = page.getByTestId('plugins').locator(`[data-plugin="${http}"]`)
    const update = row.getByRole('button', { name: 'Update HTTP to 9.0.0' })
    await expect(update).toHaveText('Update to 9.0.0')
    await expect(page.getByTestId('plugins').locator('[data-plugin="Naqel.Plugin.BitTorrent"]').getByTestId('plugin-update')).toHaveCount(0)
    await settled(page)
    await page.screenshot({ path: `${screenshots}/plugin-update.png` })

    await update.click()
    await expect(toast(page, "Couldn't install HTTP")).toBeVisible()
  })

  test("the first plugin from someone is asked about, and a source that can't be reached is said", async ({ page }) => {
    // What nuget.org would answer, made up, as the tests have no internet
    const greeting = {
      id: 'Acme.Greeting', version: '1.2.0', title: 'Greeting', description: 'Says hello', authors: 'Someone', category: 'integration', source: 'https://api.nuget.org/v3/index.json',
      compatible: true, official: false, owners: ['acme'], verified: true, newPublisher: true, replacesAnother: false, homePage: 'https://example.test/greeting', license: 'MIT', licensePage: 'https://licenses.nuget.org/MIT',
    }
    await page.route('**/api/v1/plugins/catalog*', (route) => route.fulfill({ json: { packages: [greeting], unreachableSources: ['https://feed.example.test/index.json'] } }))
    const asked: string[] = []
    await page.route('**/api/v1/plugins/Acme.Greeting/install*', (route) => {
      asked.push(route.request().url())
      return route.fulfill({ status: 204 })
    })
    await page.goto('/settings/plugins')
    await page.getByTestId('add-plugin').click()
    const adding = page.getByRole('dialog', { name: 'Add a plugin' })
    const found = adding.locator('[data-package="Acme.Greeting"]')
    await expect(found).toContainText('by acme')
    await expect(found).toContainText('Verified')
    await expect(found.getByRole('link', { name: 'Home page' })).toHaveAttribute('href', 'https://example.test/greeting')
    await expect(found.getByRole('link', { name: 'License: MIT' })).toBeVisible()
    await expect(adding.getByTestId('unreachable')).toContainText("Couldn't reach https://feed.example.test/index.json")

    await found.getByRole('button', { name: /^Install / }).click()
    const question = page.getByRole('dialog', { name: 'Install Greeting?' })
    await expect(question).toContainText("You haven't installed a plugin from acme before.")
    await settled(page)
    await page.screenshot({ path: `${screenshots}/new-publisher.png` })
    await question.getByRole('button', { name: 'Cancel' }).click()
    await expect(question).toHaveCount(0)
    expect(asked).toHaveLength(0)

    await found.getByRole('button', { name: /^Install / }).click()
    await question.getByRole('button', { name: 'Install' }).click()
    await expect(toast(page, 'installed')).toBeVisible()
    expect(asked).toHaveLength(1)
  })

  test("a plugin of the user's own is installed from its folder or its package", async ({ page, request }, info) => {
    // Its assembly is none, so it's installed and says it didn't load: that the server unpacked the folder is what counts here
    const folder = info.outputPath('net10.0')
    await mkdir(join(folder, 'locales'), { recursive: true })
    await writeFile(join(folder, 'plugin.json'), JSON.stringify({ id: 'My.Plugin', name: 'My plugin', version: '1.2.0', abstractionsVersion: '3.0.0', assembly: 'My.Plugin.dll' }))
    await writeFile(join(folder, 'My.Plugin.dll'), 'none')
    await writeFile(join(folder, 'locales', 'de.json'), '{}')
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
    await expect(toast(page, 'My plugin 1.2.0 is installed, but failed to load')).toBeVisible()
    await adding.getByRole('button', { name: 'Done' }).click()
    await expect(page.locator('[data-plugin="My.Plugin"]')).toContainText('Local')
    expect((await request.delete('/api/v1/plugins/My.Plugin')).ok()).toBeTruthy()
  })

  test('a link nothing handles finds its plugin from New, which adds it once the plugin is installed', async ({ page, request }) => {
    await feedOnly(request)
    expect((await request.delete(`/api/v1/plugins/${http}`)).ok()).toBeTruthy()
    await page.goto('/transfers')
    await pasteLinks(page, 'https://example.test/a.iso')
    const adding = newOf(page)
    await adding.getByRole('button', { name: 'Add transfer' }).click()
    await expect(itemIn(page, 'https://example.test/a.iso').getByRole('alert')).toBeVisible()

    await adding.getByRole('button', { name: 'Find a plugin for http links' }).click()
    const finding = page.getByRole('dialog', { name: 'Find a plugin' })
    await expect(finding.getByLabel('Search plugins')).toHaveValue('http')
    const found = finding.getByTestId('catalog').locator(`[data-package="${http}"]`)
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
