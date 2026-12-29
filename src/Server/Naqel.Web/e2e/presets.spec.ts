import { expect, test } from '@playwright/test'
import { takeAdded } from './jobs'
import { itemIn, newOf, pasteLinks } from './new'
import { screenshots, servers, settled } from './servers'

// yt-dlp's presets: the user's own, set up with the plugin's list on the server, and what New makes of them, whose looks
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
  await page.goto(`/settings/plugins/yt-dlp`)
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
  await dialog.getByRole('combobox', { name: 'SponsorBlock segments' }).click()
  await page.getByRole('option', { name: 'Remove' }).click()
  await expect(dialog.getByLabel('Segment types')).toContainText('Sponsors')
  await dialog.getByLabel('File name').fill('{artist}/{year}')
  await settled(page)
  await page.screenshot({ path: `${screenshots}/preset.png` })

  await dialog.getByRole('button', { name: 'Add', exact: true }).click()
  await expect(dialog.getByRole('alert')).toContainText('Unknown placeholder in file name: {year}')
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
        resolver: 'ytdlp',
        view: {
          title: 'Me at the zoo',
          facts: [],
          refreshOn: ['preset', 'options'],
          blocks: [
            {
              type: 'fields',
              fields: [
                choice('preset', 'Preset', ['none', 'music', 'anywhere', 'archive', own], preset, { choiceTitles: { none: 'None', music: 'Music', anywhere: 'Maximum compatibility', archive: 'Archive', [own]: 'For the TV' } }),
                choice('quality', 'Quality', music ? ['audio'] : ['best', '1080p', '720p', 'audio'], music ? 'audio' : preset === own ? '1080p' : 'best', { choiceTitles: { best: 'Best', audio: 'Audio only' } }),
                ...(music
                  ? [choice('audioFile', 'Save audio as', ['original', 'm4a', 'mp3'], 'm4a')]
                  : [choice('subtitles', 'Subtitles', ['de', 'en'], preset === own ? 'de' : null, { multiple: true, choiceTitles: { de: 'Deutsch', en: 'English' } })]),
                { key: 'from', title: 'Start time', kind: 'Text', choices: [], choiceTitles: {}, advanced: true },
                { key: 'to', title: 'End time', kind: 'Text', choices: [], choiceTitles: {}, advanced: true },
                { key: 'name', title: 'File name', kind: 'Text', description: 'Of {title} and more.', default: '{title} [{id}]', choices: [], choiceTitles: {}, advanced: true },
                { key: 'cover', title: 'Cover', kind: 'Boolean', description: 'Puts the thumbnail into the file.', default: music ? 'true' : 'false', choices: [], choiceTitles: {}, advanced: true },
                { key: 'options', title: 'Extra options', kind: 'Text', description: "yt-dlp's own, for what has no field.", multiline: true, choices: [], choiceTitles: {}, advanced: true },
              ],
            },
            // What the plugin leaves out of the options typed
            ...(settings.options?.includes('--exec') ? [{ type: 'notice', tone: 'Warning', title: 'Some options are ignored', text: '--exec: can run other programs.', key: 'notices.leftOut', arguments: { why: '--exec: can run other programs.' } }] : []),
          ],
        },
      },
    })
  })
  const posted = await takeAdded<{ settings: unknown }>(page, { code: 'Failed', message: 'Only a test' })

  await page.goto('/transfers')
  await pasteLinks(page, link)
  const card = itemIn(page)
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
  await expect(card.getByLabel('Start time')).toHaveCount(0)
  await settled(page)
  await page.screenshot({ path: `${screenshots}/new-preset.png` })
  // What most leave as it is comes once asked for; the options are looked at once their field is left
  await card.getByRole('button', { name: 'More options' }).click()
  await card.getByLabel('Start time').fill('1:30')
  await expect(card.getByLabel('File name')).toHaveValue('{title} [{id}]')
  await card.getByLabel('Extra options').fill('--retries 5 --exec rm')
  expect(asked.some((settings) => settings.options !== undefined)).toBe(false)
  await card.getByLabel('Extra options').blur()
  await expect(card.locator('[data-notice="notices.leftOut"]')).toContainText('--exec: can run other programs.')
  await settled(page)
  // Not of the full page: the browser resizes the page for that, which can put New elsewhere on it, with the options closed
  await page.screenshot({ path: `${screenshots}/new-more-options.png` })
  await card.getByRole('button', { name: 'Fewer options' }).click()
  await newOf(page).getByRole('button', { name: 'Add transfer' }).click()

  await expect.poll(() => posted.length).toBe(1)
  // Without the file name and the cover, which weren't changed
  expect(posted[0]!.settings).toEqual({ ytdlp: { preset: own, quality: '1080p', subtitles: '', from: '1:30', options: '--retries 5 --exec rm' } })
  expect(asked.map((settings) => settings.preset)).toEqual([undefined, 'music', own, own])
})

test('what every video is downloaded with is set on the plugin\'s page, where its options can be tried', async ({ page, request }) => {
  await page.goto(`/settings/plugins/yt-dlp`)
  const settings = page.getByTestId('plugin-settings')
  await expect(settings.getByRole('heading', { name: 'Videos', level: 2 })).toBeVisible()
  await settings.getByLabel('Cover').click()
  await settings.getByLabel('File name').fill('{channel}/{title}')
  // Only what's left out: yt-dlp, which would try the others, isn't there
  await settings.getByLabel('Extra options').fill('--exec "rm -rf /"\n--paths /etc')
  await settings.getByRole('button', { name: 'Validate options' }).click()
  await expect(page.getByText('Ignored: --exec: can run other programs. --paths: can access other files.').first()).toBeVisible()
  await settled(page)
  await page.screenshot({ path: `${screenshots}/video-settings.png`, fullPage: true })

  await settings.getByLabel('Extra options').fill('--retries 5')
  await settings.getByRole('button', { name: 'Save settings' }).last().click()
  await expect
    .poll(async () => {
      const values = (await (await request.get(`/api/v1/plugins/${id}/settings`)).json()) as { definition: { key: string }; value: string | null }[]
      return Object.fromEntries(values.filter((each) => ['cover', 'name', 'options'].includes(each.definition.key)).map((each) => [each.definition.key, each.value]))
    })
    .toEqual({ cover: 'true', name: '{channel}/{title}', options: '--retries 5' })
  // As they were, for the tests after it
  await request.put(`/api/v1/plugins/${id}/settings`, { data: { cover: null, name: null, options: null } })
})
