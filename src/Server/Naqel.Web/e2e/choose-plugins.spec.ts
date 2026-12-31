import { expect, test } from '@playwright/test'
import { itemIn, pasteLinks } from './new'
import { screenshots, servers, settled } from './servers'

test.use({ baseURL: servers.new })

const webPage = 'https://video.example.com/watch?v=one'

test('a new Naqel offers its plugins once, none chosen, and New finds the one a web page needs', async ({ page, request }) => {
  const installed = async () => ((await (await request.get('/api/v1/plugins')).json()) as { id: string; builtIn: boolean }[]).filter((plugin) => !plugin.builtIn).map((plugin) => plugin.id)
  // Whatever it's opened with stays for after
  await page.goto('/locations')
  await expect(page).toHaveURL('/choose-plugins?next=/locations')
  const offered = page.getByTestId('choose-plugins')
  await expect(offered.getByRole('checkbox')).toHaveCount(9)
  await expect(offered.getByRole('checkbox', { checked: true })).toHaveCount(0)
  await expect(offered.getByRole('button', { name: 'Install plugin' })).toBeDisabled()
  await settled(page)
  await page.screenshot({ path: `${screenshots}/choose-plugins.png`, fullPage: true })

  await offered.getByRole('checkbox', { name: 'ntfy' }).click()
  await offered.getByRole('checkbox', { name: 'Gotify' }).click()
  await offered.getByRole('button', { name: 'Install 2 plugins' }).click()
  // Nothing says who publishes what's in a folder, so it asks, once for both
  await page.getByRole('dialog', { name: /^Install .*\?$/ }).getByRole('button', { name: 'Install' }).click()
  await expect(page).toHaveURL('/locations')
  expect((await installed()).sort()).toEqual(['Naqel.Plugin.Gotify', 'Naqel.Plugin.Ntfy'])

  // It isn't offered again
  await page.goto('/transfers')
  await pasteLinks(page, webPage)
  await expect(page).toHaveURL('/transfers')
  await expect(itemIn(page, webPage).getByTestId('page-only')).toContainText('Only the page itself will be transferred.')
  await settled(page)
  await page.screenshot({ path: `${screenshots}/new-page-only.png` })
  await itemIn(page, webPage).getByRole('button', { name: 'Find a plugin for videos' }).click()
  const finding = page.getByRole('dialog', { name: 'Find a plugin' })
  await expect(finding.getByTestId('catalog').locator('[data-package]')).toHaveCount(1)
  await expect(finding.getByTestId('catalog').locator('[data-package="Naqel.Plugin.YtDlp"]').getByRole('button', { name: /^Install / })).toBeEnabled()
})
