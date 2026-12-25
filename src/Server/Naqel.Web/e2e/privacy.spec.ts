import { expect, test } from '@playwright/test'
import { servers, setAppearance } from './servers'

test.use({ baseURL: servers.open })

// Switching to dark changes Naqel's settings, which the other tests share
test.afterEach(({ request }) => setAppearance(request, { scheme: 'System' }))

// NFR-SEC-07: the UI asks nothing of anyone but its own server, not for fonts, icons or anything else
test('the web UI talks only to its own server', async ({ page }) => {
  const elsewhere: string[] = []
  page.on('request', (request) => {
    const url = new URL(request.url())
    if (url.origin !== new URL(servers.open).origin && !url.protocol.startsWith('data') && !url.protocol.startsWith('blob')) {
      elsewhere.push(request.url())
    }
  })

  for (const path of ['/transfers', '/transfers?group=attention', '/locations', '/settings/plugins', '/settings/accounts', '/settings/access', '/settings/transfers', '/settings/about']) {
    await page.goto(path)
    await expect(page.getByRole('heading', { level: 1 })).toBeVisible()
  }
  await page.getByRole('button', { name: 'Switch to dark mode' }).click()
  await page.getByTestId('no-password').getByRole('button', { name: 'Set password' }).click()
  await expect(page.getByRole('dialog')).toBeVisible()
  await page.keyboard.press('Escape')
  await page.waitForLoadState('networkidle')

  expect(elsewhere).toEqual([])
})
