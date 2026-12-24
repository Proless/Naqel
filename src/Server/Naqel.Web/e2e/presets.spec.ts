import { expect, test } from '@playwright/test'
import { screenshots, servers, settled } from './servers'

// yt-dlp's presets: the user's own, set up with the plugin's list in the image, and what New makes of them, whose looks
// at a link are answered here, as they need the internet
test.use({ baseURL: servers.open })

const id = 'Naqel.Plugin.YtDlp'
const link = 'https://www.youtube.com/watch?v=jNQXAC9IVRw'
type Entry = { id: string; name: string; settings: Record<string, string> }

test.afterEach(async ({ request }) => {
  const entries = (await (await request.get(`/api/v1/plugins/${id}/entries`)).json()) as Entry[]
  for (const entry of entries) await request.delete(`/api/v1/plugins/${id}/entries/${entry.id}`)
})

test("a preset of the user's own is set up in yt-dlp's settings, which refuse a name that names nothing", async ({ page, request }) => {
  await page.goto(`/settings/plugins/${id}`)
  await page.getByRole('button', { name: 'Add Preset' }).click()
  const dialog = page.getByRole('dialog', { name: 'Add Preset' })
  await dialog.getByLabel('Name', { exact: true }).fill('For the car')
  // The sound alone has no codec, subtitles or HDR to set
  await expect(dialog.getByRole('combobox', { name: 'Codec' })).toBeVisible()
  await dialog.getByRole('combobox', { name: 'Quality' }).click()
  await page.getByRole('option', { name: 'Audio only' }).click()
  await expect(dialog.getByRole('combobox', { name: 'Codec' })).toHaveCount(0)
  await expect(dialog.getByLabel('Subtitles')).toHaveCount(0)
  await dialog.getByRole('combobox', { name: 'Save audio as' }).click()
  await page.getByRole('option', { name: 'mp3' }).click()
  await dialog.getByRole('combobox', { name: 'Sponsors and more' }).click()
  await page.getByRole('option', { name: 'Cut out' }).click()
  await expect(dialog.getByLabel('Which parts')).toContainText('Sponsors')
  await dialog.getByLabel('File name').fill('{artist}/{year}')
  await settled(page)
  await page.screenshot({ path: `${screenshots}/preset.png` })

  await dialog.getByRole('button', { name: 'Add', exact: true }).click()
  await expect(dialog.getByRole('alert')).toContainText("A file name can't have {year}")
  await dialog.getByLabel('File name').fill('{artist}/{title}')
  await dialog.getByRole('button', { name: 'Add', exact: true }).click()
  await expect(dialog).toHaveCount(0)

  await expect(page.getByTestId('entries-preset')).toContainText('For the car')
  await expect(page.getByTestId('entries-preset')).toContainText('Audio only')
  await settled(page)
  await page.screenshot({ path: `${screenshots}/presets.png`, fullPage: true })
  const [entry] = (await (await request.get(`/api/v1/plugins/${id}/entries`)).json()) as Entry[]
  expect(entry!.settings).toMatchObject({ quality: 'audio', audioFile: 'mp3', segments: 'remove', name: '{artist}/{title}' })
})

test('New starts from a preset, and sends it with what was changed after', async ({ page, request }) => {
  const added = await request.post(`/api/v1/plugins/${id}/entries`, { data: { kind: 'preset', name: 'For the TV', settings: { quality: '1080p', subtitles: 'de' } } })
  expect(added.ok(), await added.text()).toBe(true)
  const own = ((await added.json()) as Entry).id
  const asked: Record<string, string>[] = []
  const choice = (key: string, title: string, choices: string[], value: string | null, more: object = {}) => ({ key, title, kind: 'Choice', choices, default: value, choiceTitles: {}, choiceFacts: {}, multiple: false, ...more })
  // As the plugin answers each: the form starts from what the preset says
  await page.route('**/api/v1/jobs/inspect', (route) => {
    const settings = (route.request().postDataJSON() as { settings: Record<string, string> }).settings
    asked.push(settings)
    const preset = settings.preset ?? 'none'
    const music = preset === 'music'
    return route.fulfill({
      json: {
        engine: 'ytdlp',
        view: {
          title: 'Me at the zoo',
          facts: [],
          refreshOn: ['preset'],
          blocks: [
            {
              type: 'fields',
              fields: [
                choice('preset', 'Preset', ['none', 'music', 'anywhere', 'archive', own], preset, { choiceTitles: { none: 'None', music: 'Music', anywhere: 'Plays everywhere', archive: 'Archive', [own]: 'For the TV' } }),
                choice('quality', 'Quality', music ? ['audio'] : ['best', '1080p', '720p', 'audio'], music ? 'audio' : preset === own ? '1080p' : 'best', { choiceTitles: { best: 'Best', audio: 'Audio only' } }),
                ...(music
                  ? [choice('audioFile', 'Save audio as', ['original', 'm4a', 'mp3'], 'm4a')]
                  : [choice('subtitles', 'Subtitles', ['de', 'en'], preset === own ? 'de' : null, { multiple: true, choiceTitles: { de: 'Deutsch', en: 'English' } })]),
                { key: 'from', title: 'Start at', kind: 'Text', choices: [], choiceTitles: {} },
                { key: 'to', title: 'End at', kind: 'Text', choices: [], choiceTitles: {} },
              ],
            },
          ],
        },
      },
    })
  })
  const posted: { settings: unknown }[] = []
  await page.route('**/api/v1/jobs', (route) => {
    if (route.request().method() !== 'POST') return route.fulfill({ json: [] })
    posted.push(route.request().postDataJSON())
    return route.fulfill({ status: 422, json: { code: 'Failed', detail: 'Only a test' } })
  })

  await page.goto('/transfers')
  await page.getByRole('button', { name: /^New\b/ }).click()
  const dialog = page.getByRole('dialog', { name: 'New transfer' })
  await dialog.getByLabel('Links').fill(link)
  const card = dialog.locator('[data-link]')
  await card.getByRole('combobox', { name: 'Preset' }).click()
  await settled(page)
  await page.screenshot({ path: `${screenshots}/new-preset-choices.png` })
  await page.getByRole('option', { name: 'Music' }).click()
  await expect(card.getByRole('combobox', { name: 'Save audio as' })).toContainText('m4a')
  await expect(card.getByLabel('Subtitles')).toHaveCount(0)
  await settled(page)
  await page.screenshot({ path: `${screenshots}/new-preset-music.png` })

  await card.getByRole('combobox', { name: 'Preset' }).click()
  await page.getByRole('option', { name: 'For the TV' }).click()
  await expect(card.getByRole('combobox', { name: 'Quality' })).toContainText('1080p')
  await expect(card.getByLabel('Subtitles')).toContainText('Deutsch')
  // Without its subtitles after all, and only a part
  await card.getByLabel('Subtitles').click()
  await page.getByRole('option', { name: 'Deutsch' }).click()
  await page.keyboard.press('Escape')
  await card.getByLabel('Start at').fill('1:30')
  await settled(page)
  await page.screenshot({ path: `${screenshots}/new-preset.png` })
  await dialog.getByRole('button', { name: 'Add download' }).click()

  await expect.poll(() => posted.length).toBe(1)
  expect(posted[0]!.settings).toEqual({ ytdlp: { preset: own, quality: '1080p', subtitles: '', from: '1:30' } })
  expect(asked.map((settings) => settings.preset)).toEqual([undefined, 'music', own])
})
