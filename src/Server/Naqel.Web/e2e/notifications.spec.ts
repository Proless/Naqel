import { expect, test, type APIRequestContext } from '@playwright/test'
import { screenshots, servers, settled } from './servers'

const notifications = 'Naqel.Plugin.Notifications'

async function setting(request: APIRequestContext, key: string): Promise<{ value: string | null; isSet: boolean }> {
  const settings = (await (await request.get(`/api/v1/plugins/${notifications}/settings`)).json()) as {
    definition: { key: string }
    value: string | null
    isSet: boolean
  }[]
  return settings.find((found) => found.definition.key === key)!
}

test.use({ baseURL: servers.open })

test('notifications come with Naqel, on for completed and failed transfers, and are sent where their settings say', async ({ page, request }) => {
  await page.goto('/plugins')
  const row = page.getByTestId('plugins').locator(`[data-plugin="${notifications}"]`)
  await expect(row).toContainText('Tells ntfy, Gotify or a webhook when a transfer completes or fails.')

  await row.getByRole('button', { name: 'Settings' }).click()
  const panel = page.getByTestId('plugin-settings')
  await expect(panel.getByLabel('When a transfer completes')).toBeChecked()
  await expect(panel.getByLabel('When a transfer fails')).toBeChecked()
  await panel.getByLabel('ntfy topic', { exact: true }).fill('https://ntfy.example.com/naqel-e2e')
  await panel.getByLabel('When a transfer completes').click()
  await settled(page)
  await page.screenshot({ path: `${screenshots}/notifications-settings.png`, fullPage: true })
  await page.getByRole('button', { name: 'Save settings' }).click()
  await expect.poll(async () => (await setting(request, 'ntfyUrl')).value).toBe('https://ntfy.example.com/naqel-e2e')
  expect(await setting(request, 'completed')).toMatchObject({ value: 'false', isSet: true })

  // Back as it was, for the other tests on this server
  await panel.getByLabel('ntfy topic', { exact: true }).fill('')
  await panel.getByLabel('When a transfer completes').click()
  await page.getByRole('button', { name: 'Save settings' }).click()
  await expect.poll(async () => (await setting(request, 'ntfyUrl')).isSet).toBe(false)
})
