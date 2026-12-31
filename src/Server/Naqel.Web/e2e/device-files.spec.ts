import { expect, test, type APIRequestContext } from '@playwright/test'
import { randomBytes } from 'node:crypto'
import { mkdir, writeFile } from 'node:fs/promises'
import { newOf, pickOfDevice, sendTo } from './new'
import { ensureLocations, screenshots, servers, settled } from './servers'

// Files and folders of the device the browser is on, sent as their transfers read them
test.use({ baseURL: servers.actions })

type Transfer = { id: string; state: string; reference: string; progress: { transferred: number; total: number | null }; error: { key: string } | null }
const transfersOf = async (request: APIRequestContext) => (await (await request.get('/api/v1/transfers')).json()) as Transfer[]
const completed = (request: APIRequestContext) => expect.poll(async () => (await transfersOf(request)).map(({ state }) => state), { timeout: 20_000 }).not.toContainEqual(expect.not.stringMatching('Completed'))

/** What a file on the WebDAV server has in it, where the tests can look themselves; what's elsewhere is copied there first. */
const onWebDav = async (request: APIRequestContext, path: string) => (await request.get(`${servers.webdav}/${path}`)).body()
async function copyToWebDav(request: APIRequestContext, reference: string, folder: string): Promise<void> {
  expect((await request.post('/api/v1/transfers', { data: { reference, destination: `location://e2e-dav/${encodeURIComponent(folder)}/` } })).status()).toBe(201)
  await completed(request)
}

test.beforeEach(async ({ request }) => {
  await ensureLocations(request)
  for (const transfer of await transfersOf(request)) await request.delete(`/api/v1/transfers/${transfer.id}`)
  for (const data of [
    { name: 'e2e-dav', kind: 'webdav', settings: { url: `${servers.webdav}/` } },
    { name: 'e2e-share', kind: 'smb', settings: { host: servers.smb, share: 'media', user: 'me', password: 'secret' } },
  ]) {
    const added = await request.post('/api/v1/locations', { data })
    if (added.status() !== 409) expect(added.ok(), await added.text()).toBe(true)
  }
})

/** A name of its own for each run, as what one saved stays where the tests can't delete it. */
const unique = (name: string) => `${name} ${randomBytes(4).toString('hex')}`

test('a folder chosen goes to a share, and a file dropped to a WebDAV server, as they are', async ({ page, request }, info) => {
  const trip = unique('Trip')
  const folder = info.outputPath(trip)
  await mkdir(`${folder}/day 1`, { recursive: true })
  const [first, second, dropped] = [randomBytes(9_000_000), randomBytes(50_000), randomBytes(300_000)]
  await writeFile(`${folder}/day 1/a #1.bin`, first)
  await writeFile(`${folder}/b.bin`, second)
  await writeFile(`${folder}/empty.txt`, '')
  await page.goto('/transfers')
  await expect(page.getByText('No transfers yet')).toBeVisible()

  await pickOfDevice(page, 'Folder from this device…', folder)
  const adding = newOf(page)
  await expect(adding.getByRole('list', { name: 'Links and files' })).toContainText(new RegExp(`${trip}.*Upload.*Your device.*9\\.\\d+ MB`, 's'))
  await sendTo(page, /e2e-share/)
  await settled(page)
  await page.screenshot({ path: `${screenshots}/new-device-folder.png` })
  await adding.getByRole('button', { name: 'Add transfer' }).click()
  await expect(adding).toHaveCount(0)

  // Dropped where a new transfer starts, as a browser hands it over
  const name = `${unique('dropped')}.bin`
  const handed = await page.evaluateHandle(
    ({ name, content }) => {
      const files = new DataTransfer()
      files.items.add(new File([Uint8Array.from(atob(content), (c) => c.charCodeAt(0))], name))
      return files
    },
    { name, content: dropped.toString('base64') },
  )
  await page.getByRole('textbox', { name: 'From', exact: true }).dispatchEvent('drop', { dataTransfer: handed })
  await expect(adding).toContainText(name)
  await sendTo(page, /e2e-dav/)
  await adding.getByRole('button', { name: 'Add transfer' }).click()
  await expect(adding).toHaveCount(0)

  await expect.poll(async () => (await transfersOf(request)).length).toBe(2)
  await completed(request)
  expect(dropped.equals(await onWebDav(request, encodeURIComponent(name)))).toBe(true)
  await copyToWebDav(request, `location://e2e-share/${encodeURIComponent(trip)}/`, `copy ${trip}`)
  expect(first.equals(await onWebDav(request, `${encodeURIComponent(`copy ${trip}`)}/day%201/a%20%231.bin`))).toBe(true)
  expect(second.equals(await onWebDav(request, `${encodeURIComponent(`copy ${trip}`)}/b.bin`))).toBe(true)
  expect(await onWebDav(request, `${encodeURIComponent(`copy ${trip}`)}/empty.txt`)).toHaveLength(0)
})

test('a transfer whose page was loaded again waits, and goes on where it was once its file is chosen again', async ({ page, request }, info) => {
  const settings = (await (await request.get('/api/v1/settings')).json()) as object
  const limit = async (maxBytesPerSecond: number) => expect((await request.put('/api/v1/settings', { data: { ...settings, maxBytesPerSecond } })).ok()).toBe(true)
  const content = randomBytes(20_000_000)
  const name = `${unique('film')}.mkv`
  const path = info.outputPath(name)
  await writeFile(path, content)
  try {
    await limit(3_000_000)
    await page.goto('/transfers')
    await expect(page.getByText('No transfers yet')).toBeVisible()
    await pickOfDevice(page, 'Files from this device…', path)
    await sendTo(page, /e2e-out/)
    await newOf(page).getByRole('button', { name: 'Add transfer' }).click()
    await expect.poll(async () => (await transfersOf(request))[0]?.progress.transferred ?? 0, { timeout: 10_000 }).toBeGreaterThan(3_000_000)

    await page.reload()
    await limit(0)
    const row = page.locator('[data-transfer]')
    await expect(row).toContainText('Waiting for your device', { timeout: 15_000 })
    await expect(page.getByRole('region', { name: 'Needs attention' })).toContainText(name)
    const had = (await transfersOf(request))[0]!.progress.transferred
    expect(had).toBeGreaterThan(3_000_000)
    await settled(page)
    await page.screenshot({ path: `${screenshots}/waits-for-device.png` })

    // Another file isn't what it was
    const again = async (file: string) => {
      const choosing = page.waitForEvent('filechooser')
      await row.getByRole('button', { name: 'Choose the file again' }).click()
      await (await choosing).setFiles(file)
    }
    const other = info.outputPath('other.mkv')
    await writeFile(other, 'other')
    await again(other)
    await expect(page.getByText("The files don't match", { exact: true })).toBeVisible()

    // Only the rest is sent
    let sent = 0
    page.on('request', (each) => {
      if (each.method() === 'PUT' && each.url().includes('/device-files/')) sent = Math.max(sent, 1)
      if (each.method() === 'PUT' && each.url().endsWith('offset=0')) sent = 2
    })
    await again(path)
    await expect(row).toHaveAttribute('data-state', 'Completed', { timeout: 15_000 })
    expect(sent).toBe(1)
    await copyToWebDav(request, `location://e2e-out/${encodeURIComponent(name)}`, `again ${name}`)
    expect(content.equals(await onWebDav(request, `${encodeURIComponent(`again ${name}`)}/${encodeURIComponent(name)}`))).toBe(true)
  } finally {
    await limit(0)
  }
})
