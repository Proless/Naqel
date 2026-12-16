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

// A toast's title and description, not the copy their live region reads out
const toast = (page: Page, title: string) => page.locator('[data-slot="title"]', { hasText: title })
const toastDescription = (page: Page, text: string) => page.locator('[data-slot="description"]', { hasText: text })

// Its page in Settings, through the settings' menu
async function openSettings(page: Page, plugin: string) {
  await page.goto('/settings/plugins')
  const name = { 'Naqel.Plugin.Ntfy': 'ntfy', 'Naqel.Plugin.Gotify': 'Gotify', 'Naqel.Plugin.Webhook': 'Webhook' }[plugin]!
  await page.getByRole('navigation', { name: 'Settings pages' }).getByRole('link', { name, exact: true }).click()
  await expect(page).toHaveURL(`/settings/plugins/${plugin}`)
  return page.getByTestId('plugin-settings')
}

test.use({ baseURL: servers.open })

test('ntfy, Gotify and webhooks come with Naqel as plugins of their own, each with only its own settings', async ({ page }) => {
  const every = ['Topic', 'Access token', 'Server', 'App token']
  for (const [plugin, fields] of [
    ['Naqel.Plugin.Ntfy', ['Topic', 'Access token']],
    ['Naqel.Plugin.Gotify', ['Server', 'App token']],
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
  // Webhooks are a list, each with settings of its own, and none of the plugin's
  await openSettings(page, 'Naqel.Plugin.Webhook')
  const webhooks = page.getByTestId('entries-webhook')
  // The plugin's section, and its list's
  await expect(page.getByRole('heading', { name: 'Webhook', level: 2 })).toHaveCount(2)
  await expect(webhooks.getByRole('button', { name: 'Add Webhook' })).toBeVisible()
  await expect(page.getByLabel('When a transfer completes')).toHaveCount(0)
  await expect(page.getByRole('button', { name: 'Save settings' })).toHaveCount(0)
})

test('webhooks are added, each with its own authentication, changed and removed', async ({ page, request }) => {
  const webhook = 'Naqel.Plugin.Webhook'
  type Entry = { id: string; name: string; settings: Record<string, string>; secrets: string[] }
  const entries = async () => (await (await request.get(`/api/v1/plugins/${webhook}/entries`)).json()) as Entry[]
  await openSettings(page, webhook)
  const list = page.getByTestId('entries-webhook')

  await list.getByRole('button', { name: 'Add Webhook' }).click()
  const dialog = page.getByRole('dialog', { name: 'Add Webhook' })
  await dialog.getByLabel('Name').fill('Home Assistant')
  await dialog.getByLabel('URL').fill('ftp://hooks.example.com/naqel')
  // Only what the authentication chosen needs
  await expect(dialog.getByLabel('Token')).toHaveCount(0)
  await dialog.getByRole('combobox', { name: 'Authentication' }).click()
  await page.getByRole('option', { name: 'Bearer token' }).click()
  await expect(dialog.getByLabel('Token')).toBeVisible()
  await expect(dialog.getByLabel('User name')).toHaveCount(0)
  await dialog.getByLabel('Token').fill('t0ken-e2e')
  await dialog.getByRole('button', { name: 'Add', exact: true }).click()
  await expect(dialog.getByRole('alert')).toContainText("Not saved: ")
  await expect(dialog.getByRole('alert')).toContainText("ftp://hooks.example.com/naqel isn't an http or https URL")
  await dialog.getByLabel('URL').fill('https://hooks.example.com/naqel')
  await settled(page)
  await page.screenshot({ path: `${screenshots}/webhook-dialog.png`, fullPage: true })
  await dialog.getByRole('button', { name: 'Add', exact: true }).click()
  await expect(dialog).toBeHidden()
  await expect(list.getByText('https://hooks.example.com/naqel')).toBeVisible()
  const [added] = await entries()
  expect(added).toMatchObject({ name: 'Home Assistant', settings: { url: 'https://hooks.example.com/naqel', authentication: 'bearer' }, secrets: ['token'] })
  await settled(page)
  await page.screenshot({ path: `${screenshots}/webhooks.png`, fullPage: true })

  // A custom header instead: the token goes, the header's name and value come
  await list.getByRole('button', { name: 'Edit Home Assistant' }).click()
  const edit = page.getByRole('dialog', { name: 'Edit Home Assistant' })
  await expect(edit.getByLabel('Token')).toHaveAttribute('placeholder', 'Saved. Type to replace.')
  await edit.getByRole('combobox', { name: 'Authentication' }).click()
  await page.getByRole('option', { name: 'Custom header' }).click()
  await edit.getByLabel('Header name').fill('X-Api-Key')
  await edit.getByLabel('Header value').fill('k3y-e2e')
  await edit.getByRole('button', { name: 'Save', exact: true }).click()
  await expect(edit).toBeHidden()
  await expect.poll(async () => (await entries())[0]?.secrets).toEqual(['headerValue'])
  expect((await entries())[0]?.settings).toMatchObject({ authentication: 'header', header: 'X-Api-Key' })

  // Removed, for the other tests on this server
  await list.getByRole('button', { name: 'Remove Home Assistant' }).click()
  await page.getByRole('dialog', { name: 'Remove Home Assistant?' }).getByRole('button', { name: 'Remove' }).click()
  await expect(list.getByText('None added yet.')).toBeVisible()
  expect(await entries()).toEqual([])
})

test("a plugin's notifications are set in its own settings", async ({ page, request }) => {
  const ntfy = 'Naqel.Plugin.Ntfy'
  const panel = await openSettings(page, ntfy)
  await panel.getByLabel('Topic', { exact: true }).fill('https://ntfy.example.com/naqel-e2e')
  await panel.getByLabel('When a transfer completes').click()
  await page.getByRole('button', { name: 'Save settings' }).click()
  await expect.poll(async () => (await setting(request, ntfy, 'url')).value).toBe('https://ntfy.example.com/naqel-e2e')
  // The page saves what changed all at once
  expect(await setting(request, ntfy, 'completed')).toMatchObject({ value: 'false', isSet: true })
  // The others' stay as they were
  expect((await setting(request, 'Naqel.Plugin.Gotify', 'completed')).isSet).toBe(false)

  // Back as it was, for the other tests on this server
  await panel.getByLabel('Topic', { exact: true }).fill('')
  await panel.getByLabel('When a transfer completes').click()
  await page.getByRole('button', { name: 'Save settings' }).click()
  await expect.poll(async () => (await setting(request, ntfy, 'url')).isSet).toBe(false)
  await expect.poll(async () => (await setting(request, ntfy, 'completed')).isSet).toBe(true)
})

test('a plugin checks its settings together before any is saved, and sends a test notification with what is typed', async ({ page, request }) => {
  const ntfy = 'Naqel.Plugin.Ntfy'
  const panel = await openSettings(page, ntfy)
  const send = panel.getByRole('button', { name: 'Send a test notification' })

  // Nothing typed: nowhere to send it
  await send.click()
  await expect(toast(page, 'Send a test notification')).toBeVisible()
  await expect(toastDescription(page, 'Failed: Enter where to send notifications first.')).toBeVisible()

  // A URL with no topic: the plugin refuses it, and with it the change saved beside it
  await panel.getByLabel('Topic', { exact: true }).fill('https://ntfy.example.com/')
  await panel.getByLabel('When a transfer fails').click()
  await page.getByRole('button', { name: 'Save settings' }).click()
  await expect(panel.getByRole('alert')).toHaveText('Not saved: https://ntfy.example.com/ names no topic')
  expect((await setting(request, ntfy, 'url')).isSet).toBe(false)
  expect((await setting(request, ntfy, 'failed')).isSet).toBe(false)
  await settled(page)
  await page.screenshot({ path: `${screenshots}/ntfy-refused.png`, fullPage: true })

  // A test goes with what's typed, unsaved, to where nothing answers here
  await panel.getByLabel('Topic', { exact: true }).fill('http://127.0.0.1:9/naqel-e2e')
  await send.click()
  await expect(toastDescription(page, "Failed: ntfy couldn't be reached")).toBeVisible()
  expect((await setting(request, ntfy, 'url')).isSet).toBe(false)
})

test("a webhook's test is sent from its dialog with what is typed and its saved secrets", async ({ page }) => {
  await openSettings(page, 'Naqel.Plugin.Webhook')
  await page.getByTestId('entries-webhook').getByRole('button', { name: 'Add Webhook' }).click()
  const dialog = page.getByRole('dialog', { name: 'Add Webhook' })
  const send = dialog.getByRole('button', { name: 'Send a test notification' })
  // Checked as when it's added
  await send.click()
  await expect(dialog.getByText('Enter a value.')).toBeVisible()
  await dialog.getByLabel('URL').fill('ftp://hooks.example.com/naqel')
  await send.click()
  await expect(toastDescription(page, "Failed: ftp://hooks.example.com/naqel isn't an http or https URL")).toBeVisible()
  await dialog.getByLabel('URL').fill('http://127.0.0.1:9/naqel-e2e')
  await send.click()
  await expect(toastDescription(page, "Failed: The webhook couldn't be reached")).toBeVisible()
  await settled(page)
  await page.screenshot({ path: `${screenshots}/webhook-test.png`, fullPage: true })
  // Nothing was added
  await dialog.getByRole('button', { name: 'Cancel' }).click()
  await expect(page.getByTestId('entries-webhook').getByText('None added yet.')).toBeVisible()
})
