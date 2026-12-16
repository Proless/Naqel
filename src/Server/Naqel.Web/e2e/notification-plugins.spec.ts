import { expect, test, type APIRequestContext, type Page } from '@playwright/test'
import { screenshots, servers, settled } from './servers'

async function setting(request: APIRequestContext, plugin: string, key: string): Promise<{ value: string | null; isSet: boolean }> {
  const settings = (await (await request.get(`/api/v1/plugins/${plugin}/settings`)).json()) as {
    definition: { key: string }
    value: string | null
    isSet: boolean
  }[]
  return settings.find((found) => found.definition.key === key)!
}

async function openSettings(page: Page, plugin: string) {
  await page.goto('/plugins')
  await page.getByTestId('plugins').locator(`[data-plugin="${plugin}"]`).getByRole('button', { name: 'Settings' }).click()
  return page.getByTestId('plugin-settings')
}

test.use({ baseURL: servers.open })

test('ntfy, Gotify and a webhook come with Naqel as plugins of their own, each with only its own settings', async ({ page }) => {
  const every = ['Topic', 'Access token', 'Server', 'App token', 'URL']
  for (const [plugin, fields] of [
    ['Naqel.Plugin.Ntfy', ['Topic', 'Access token']],
    ['Naqel.Plugin.Gotify', ['Server', 'App token']],
    ['Naqel.Plugin.Webhook', ['URL']],
  ] as const) {
    const panel = await openSettings(page, plugin)
    for (const field of fields) await expect(panel.getByLabel(field, { exact: true })).toBeVisible()
    await expect(panel.getByLabel('When a transfer completes')).toBeChecked()
    await expect(panel.getByLabel('When a transfer fails')).toBeChecked()
    for (const other of every.filter((field) => !(fields as readonly string[]).includes(field))) {
      await expect(panel.getByLabel(other, { exact: true })).toHaveCount(0)
    }
    if (plugin === 'Naqel.Plugin.Ntfy') {
      await settled(page)
      await page.screenshot({ path: `${screenshots}/ntfy-settings.png`, fullPage: true })
    }
  }
})

test("a plugin's notifications are set in its own settings", async ({ page, request }) => {
  const ntfy = 'Naqel.Plugin.Ntfy'
  const panel = await openSettings(page, ntfy)
  await panel.getByLabel('Topic', { exact: true }).fill('https://ntfy.example.com/naqel-e2e')
  await panel.getByLabel('When a transfer completes').click()
  await page.getByRole('button', { name: 'Save settings' }).click()
  await expect.poll(async () => (await setting(request, ntfy, 'url')).value).toBe('https://ntfy.example.com/naqel-e2e')
  expect(await setting(request, ntfy, 'completed')).toMatchObject({ value: 'false', isSet: true })
  // The others' stay as they were
  expect((await setting(request, 'Naqel.Plugin.Gotify', 'completed')).isSet).toBe(false)

  // Back as it was, for the other tests on this server
  await panel.getByLabel('Topic', { exact: true }).fill('')
  await panel.getByLabel('When a transfer completes').click()
  await page.getByRole('button', { name: 'Save settings' }).click()
  await expect.poll(async () => (await setting(request, ntfy, 'url')).isSet).toBe(false)
})
