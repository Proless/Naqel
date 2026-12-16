import { expect, test, type Page } from '@playwright/test'
import { screenshots, servers, settled } from './servers'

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

test('ntfy, Gotify and webhooks come with Naqel as plugins of their own, each a list with only its own settings', async ({ page }) => {
  const every = ['Access token', 'App token', 'Authentication']
  for (const [plugin, name, kind, fields] of [
    ['Naqel.Plugin.Ntfy', 'ntfy', 'ntfy topic', ['URL', 'Access token']],
    ['Naqel.Plugin.Gotify', 'Gotify', 'Gotify server', ['URL', 'App token']],
    ['Naqel.Plugin.Webhook', 'Webhook', 'Webhook', ['URL', 'Authentication']],
  ] as const) {
    await openSettings(page, plugin)
    // The plugin's section, and its list's, with nothing of its own to set
    // (a webhook's list is called as its plugin is)
    await expect(page.getByRole('heading', { name, level: 2, exact: true }).first()).toBeVisible()
    await expect(page.getByRole('heading', { name: kind, level: 2, exact: true }).last()).toBeVisible()
    await expect(page.getByLabel('When a transfer completes')).toHaveCount(0)
    await expect(page.getByRole('button', { name: 'Save settings' })).toHaveCount(0)
    await page.getByRole('button', { name: `Add ${kind}` }).click()
    const dialog = page.getByRole('dialog', { name: `Add ${kind}` })
    // A required field's label ends with its mark
    for (const field of fields) await expect(dialog.getByLabel(field).first()).toBeVisible()
    await expect(dialog.getByLabel('When a transfer completes')).toBeChecked()
    await expect(dialog.getByLabel('When a transfer fails')).toBeChecked()
    for (const other of every.filter((field) => !(fields as readonly string[]).includes(field))) {
      await expect(dialog.getByLabel(other)).toHaveCount(0)
    }
    if (plugin === 'Naqel.Plugin.Ntfy') {
      await settled(page)
      await page.screenshot({ path: `${screenshots}/ntfy-topic.png`, fullPage: true })
    }
    await dialog.getByRole('button', { name: 'Cancel' }).click()
  }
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

test('ntfy topics are added, checked, tried with what is typed, changed and removed', async ({ page, request }) => {
  const ntfy = 'Naqel.Plugin.Ntfy'
  type Entry = { id: string; name: string; settings: Record<string, string>; secrets: string[] }
  const entries = async (plugin: string) => (await (await request.get(`/api/v1/plugins/${plugin}/entries`)).json()) as Entry[]
  await openSettings(page, ntfy)
  const list = page.getByTestId('entries-topic')
  await list.getByRole('button', { name: 'Add ntfy topic' }).click()
  const dialog = page.getByRole('dialog', { name: 'Add ntfy topic' })
  const send = dialog.getByRole('button', { name: 'Send a test notification' })

  // A URL that names no topic is refused, for a test and when it's added
  await dialog.getByLabel('Name').fill('Phone')
  await dialog.getByLabel('URL').fill('https://ntfy.example.com/')
  await send.click()
  await expect(toast(page, 'Send a test notification')).toBeVisible()
  await expect(toastDescription(page, 'Failed: https://ntfy.example.com/ names no topic')).toBeVisible()
  await dialog.getByRole('button', { name: 'Add', exact: true }).click()
  await expect(dialog.getByRole('alert')).toHaveText('Not saved: https://ntfy.example.com/ names no topic')
  await settled(page)
  await page.screenshot({ path: `${screenshots}/ntfy-refused.png`, fullPage: true })

  // A test goes with what's typed, before it's added, to where nothing answers here
  await dialog.getByLabel('URL').fill('http://127.0.0.1:9/naqel-e2e')
  await send.click()
  await expect(toastDescription(page, "Failed: ntfy couldn't be reached")).toBeVisible()
  expect(await entries(ntfy)).toEqual([])

  await dialog.getByLabel('URL').fill('https://ntfy.example.com/naqel-e2e')
  await dialog.getByLabel('Access token').fill('tk_e2e')
  await dialog.getByLabel('When a transfer completes').click()
  await dialog.getByRole('button', { name: 'Add', exact: true }).click()
  await expect(dialog).toBeHidden()
  await expect(list.getByText('https://ntfy.example.com/naqel-e2e')).toBeVisible()
  expect(await entries(ntfy)).toMatchObject([{ name: 'Phone', settings: { url: 'https://ntfy.example.com/naqel-e2e', completed: 'false', failed: 'true' }, secrets: ['token'] }])
  // The others' stay as they were
  expect(await entries('Naqel.Plugin.Gotify')).toEqual([])

  // A second one, then the first changed, keeping its token
  await list.getByRole('button', { name: 'Add ntfy topic' }).click()
  await dialog.getByLabel('Name').fill('Public')
  await dialog.getByLabel('URL').fill('https://ntfy.sh/naqel-e2e')
  await dialog.getByRole('button', { name: 'Add', exact: true }).click()
  await expect(dialog).toBeHidden()
  await list.getByRole('button', { name: 'Edit Phone' }).click()
  const edit = page.getByRole('dialog', { name: 'Edit Phone' })
  await expect(edit.getByLabel('Access token')).toHaveAttribute('placeholder', 'Saved. Type to replace.')
  await edit.getByLabel('When a transfer completes').click()
  await edit.getByRole('button', { name: 'Save', exact: true }).click()
  await expect(edit).toBeHidden()
  await expect.poll(async () => (await entries(ntfy)).map((entry) => [entry.name, entry.settings.completed, entry.secrets])).toEqual([
    ['Phone', 'true', ['token']],
    ['Public', 'true', []],
  ])
  await settled(page)
  await page.screenshot({ path: `${screenshots}/ntfy-topics.png`, fullPage: true })

  // Removed, for the other tests on this server
  for (const name of ['Phone', 'Public']) {
    await list.getByRole('button', { name: `Remove ${name}` }).click()
    await page.getByRole('dialog', { name: `Remove ${name}?` }).getByRole('button', { name: 'Remove' }).click()
  }
  await expect(list.getByText('None added yet.')).toBeVisible()
  expect(await entries(ntfy)).toEqual([])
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
