import { expect, test, type Page } from '@playwright/test'
import { accountPage, answerAccountPage, copiedOf, entries } from './account-page'
import { screenshots, servers, settled } from './servers'

// Real-Debrid's page: the account's torrents and downloads, several of them selected, added to New for Real-Debrid, and
// deleted there once the user agreed
test.use({ baseURL: servers.open })

const [film, ubuntu, photos, manual] = entries as [(typeof entries)[0], (typeof entries)[0], (typeof entries)[0], (typeof entries)[0]]
const listOf = (page: Page, key: 'torrents' | 'downloads') => page.getByTestId('plugin-page').locator(`[data-group="${key}"]`)
const rowOf = (page: Page, id: string) => page.getByTestId('plugin-page').locator(`[data-row="${id}"]`)

// What the clipboard holds, pasted into a field of the test's own: over plain HTTP, as here, no page may read it
async function copied(page: Page): Promise<string> {
  await page.evaluate(() => document.body.appendChild(Object.assign(document.createElement('textarea'), { id: 'pasted' })).focus())
  await page.keyboard.press('Control+V')
  return page.evaluate(() => {
    const field = document.getElementById('pasted') as HTMLTextAreaElement
    field.remove()
    return field.value
  })
}

test("the account's torrents and downloads are listed apart, filtered by whether they were added, and found by name", async ({ page }) => {
  const asked = await answerAccountPage(page)
  await page.goto('/transfers')
  await page.getByRole('navigation', { name: 'Sections' }).getByRole('link', { name: 'Real-Debrid', exact: true }).click()
  await expect(page).toHaveURL(new RegExp(`${accountPage}$`))
  await expect(page.getByRole('heading', { name: 'Real-Debrid', level: 1 })).toBeVisible()
  const shown = page.getByTestId('plugin-page')
  await expect(shown.getByRole('heading', { level: 2 })).toHaveText(['Torrents', 'Downloads'])
  await expect(listOf(page, 'torrents').locator('[data-row]')).toHaveCount(2)
  await expect(listOf(page, 'downloads').locator('[data-row]')).toHaveCount(2)
  await expect(rowOf(page, manual.id).locator('[data-column="naqel"]')).toHaveText('Added')
  await expect(rowOf(page, ubuntu.id).locator('[data-column="naqel"]')).toHaveText('Not added')
  await expect(rowOf(page, ubuntu.id).locator('[data-column="state"]')).toHaveText('Downloading')
  await expect(rowOf(page, ubuntu.id).locator('[data-column="progress"]')).toHaveText('45%')
  await expect(rowOf(page, film.id).locator('[data-column="added"]')).toContainText('2026')
  await settled(page)
  await page.screenshot({ path: `${screenshots}/account-page.png` })

  await shown.getByRole('combobox', { name: 'Filter', exact: true }).click()
  await page.getByRole('option', { name: 'Not added', exact: true }).click()
  await expect(rowOf(page, manual.id)).toHaveCount(0)
  await expect(shown.locator('[data-row]')).toHaveCount(3)
  await shown.getByRole('textbox', { name: 'Filter by name' }).fill('PHOTOS')
  await expect(shown.locator('[data-row]')).toHaveCount(1)
  // The one with nothing to show stays, saying so
  await expect(listOf(page, 'downloads')).toContainText('No matching downloads')
  expect(asked.at(-1)!.values).toEqual({ filter: 'notAdded', name: 'PHOTOS' })
})

test('several selected are copied and deleted there together, once the user agreed, and stay selected as the page goes on', async ({ page }) => {
  const asked = await answerAccountPage(page)
  await page.goto(accountPage)
  const bar = page.getByRole('group', { name: 'Torrents' })
  const others = page.getByRole('group', { name: 'Downloads' })
  await rowOf(page, ubuntu.id).getByRole('checkbox').click()
  await rowOf(page, photos.id).getByRole('checkbox').click({ modifiers: ['Shift'] })
  await expect(bar).toContainText('2 selected')
  // Each list has a selection of its own
  await expect(others.getByRole('checkbox', { name: 'Select all 2' })).not.toBeChecked()
  await expect(others).not.toContainText('selected')
  // The page asks again by itself, and keeps them
  const before = asked.length
  await expect.poll(() => asked.length).toBeGreaterThan(before)
  await expect(bar).toContainText('2 selected')
  await settled(page)
  await page.screenshot({ path: `${screenshots}/account-page-selected.png` })

  await bar.getByRole('button', { name: 'Copy magnet link' }).click()
  await expect(page.locator('[data-slot="title"]', { hasText: 'Copied to clipboard' })).toBeVisible()
  expect(await copied(page)).toBe([ubuntu, photos].map(copiedOf).join('\n'))

  await bar.getByRole('button', { name: 'Delete from Real-Debrid' }).click()
  const dialog = page.getByRole('dialog')
  await expect(dialog).toContainText('permanently deleted from your Real-Debrid account')
  await expect(dialog.getByTestId('asked-for').getByRole('listitem')).toHaveText([ubuntu.name, photos.name])
  await settled(page)
  await page.screenshot({ path: `${screenshots}/account-page-delete.png` })
  await dialog.getByRole('button', { name: 'Cancel' }).click()
  await expect(dialog).toHaveCount(0)
  expect(asked.filter((each) => each.action)).toEqual([])

  await bar.getByRole('button', { name: 'Delete from Real-Debrid' }).click()
  await dialog.getByRole('button', { name: 'Delete from Real-Debrid' }).click()
  await expect(page.locator('[data-slot="title"]', { hasText: 'Deleted from Real-Debrid' })).toBeVisible()
  expect(asked.filter((each) => each.action)).toEqual([{ action: 'delete', rows: [ubuntu.id, photos.id], values: { filter: 'all' } }])
  await expect(page.locator('[data-row]')).toHaveCount(2)
  await expect(bar).toHaveCount(0)
  await expect(listOf(page, 'torrents')).toContainText('No torrents')

  // One by its row's menu
  await rowOf(page, film.id).getByRole('button', { name: `More for ${film.name}` }).click()
  await page.getByRole('menuitem', { name: 'Copy download link' }).click()
  await expect.poll(() => copied(page)).toBe(copiedOf(film))
  await rowOf(page, film.id).getByRole('button', { name: `More for ${film.name}` }).click()
  await page.getByRole('menuitem', { name: 'Delete from Real-Debrid' }).click()
  await dialog.getByRole('button', { name: 'Delete from Real-Debrid' }).click()
  await expect(rowOf(page, film.id)).toHaveCount(0)
  await expect(listOf(page, 'downloads').locator('[data-row]')).toHaveCount(1)
})
