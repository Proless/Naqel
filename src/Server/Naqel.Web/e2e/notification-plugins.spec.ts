import { expect, test, type Page } from '@playwright/test'
import { screenshots, servers, settled } from './servers'

// A toast's title and description, not the copy their live region reads out
const toast = (page: Page, title: string) => page.locator('[data-slot="title"]', { hasText: title })
const toastDescription = (page: Page, text: string) => page.locator('[data-slot="description"]', { hasText: text })

// Its page in Settings, through its row
async function openSettings(page: Page, plugin: string) {
  await page.goto('/settings/plugins')
  await page.locator(`[data-plugin="${plugin}"]`).getByRole('link', { name: 'Settings' }).click()
  await expect(page).toHaveURL(`/settings/plugins/${plugin.split('.').at(-1)!.toLowerCase()}`)
  return page.getByTestId('plugin-settings')
}

test.use({ baseURL: servers.open })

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
  await expect(toastDescription(page, "Failed: https://ntfy.example.com/ doesn't contain a topic")).toBeVisible()
  await dialog.getByRole('button', { name: 'Add', exact: true }).click()
  await expect(dialog.getByRole('alert')).toHaveText("Not saved: https://ntfy.example.com/ doesn't contain a topic")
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
