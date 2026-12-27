import type { FileChooser, Locator, Page } from '@playwright/test'

/** New once it's open, on the page above the transfers. */
export const newOf = (page: Page): Locator => page.getByTestId('new')

/** What's in New to transfer, a row each: one by what it's from, or all. */
export const itemIn = (page: Page, reference?: string): Locator => newOf(page).locator(reference === undefined ? '[data-reference]' : `[data-reference="${reference}"]`)

/** What the rows in New are from, in their order, to be polled. */
export const itemsIn = (page: Page) => (): Promise<(string | null)[]> => itemIn(page).evaluateAll((rows) => rows.map((row) => row.getAttribute('data-reference')))

/** Pastes links where a new transfer starts, on the bar or in New once it's open, as many at once as given. */
export async function pasteLinks(page: Page, ...links: string[]): Promise<void> {
  await page.getByRole('textbox', { name: 'From', exact: true }).evaluate((field, text) => {
    const clipboardData = new DataTransfer()
    clipboardData.setData('text/plain', text)
    field.dispatchEvent(new ClipboardEvent('paste', { clipboardData, bubbles: true, cancelable: true }))
  }, links.join('\n'))
}

/** Chooses where New's transfers go. */
export async function sendTo(page: Page, name: string | RegExp): Promise<void> {
  await newOf(page).getByRole('combobox', { name: 'To', exact: true }).click()
  await page.getByRole('option', { name }).click()
}

/** Chooses files or folders of a location for New, by their names. */
export async function chooseFiles(page: Page, location: string, ...names: string[]): Promise<void> {
  await page.getByRole('button', { name: 'Choose files' }).click()
  await page.getByRole('menuitem', { name: 'From a location…' }).click()
  const dialog = page.getByRole('dialog', { name: 'Choose files' })
  await dialog.getByRole('combobox', { name: 'Location' }).click()
  await page.getByRole('option', { name: location, exact: true }).click()
  for (const name of names) await dialog.getByRole('checkbox', { name: `Choose ${name}` }).check()
  await dialog.getByRole('button', { name: 'Choose', exact: true }).click()
}

/** Chooses files, or a folder by its path, of the device the browser is on, by a menu's item. */
export async function pickOfDevice(page: Page, item: string, files: Parameters<FileChooser['setFiles']>[0]): Promise<void> {
  await page.getByRole('button', { name: 'Choose files' }).click()
  const choosing = page.waitForEvent('filechooser')
  await page.getByRole('menuitem', { name: item }).click()
  await (await choosing).setFiles(files)
}
