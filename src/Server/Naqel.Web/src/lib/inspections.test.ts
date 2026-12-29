import { describe, expect, it } from 'vitest'
import { choiceSize, fieldsForEach, inspectionDrafts, inspectionValues, itemsChoices, mayBePage, nothingChosen, transfersForEach } from './inspections'
import type { PluginView } from './views'
import type { SettingDefinition } from './settings'

const setting = (key: string, kind: SettingDefinition['kind'], more: Partial<SettingDefinition> = {}): SettingDefinition => ({
  key, title: key, kind, description: null, default: null, choices: [], choiceTitles: {}, choiceFacts: {}, multiple: false, visibleWhen: null, required: false, multiline: false, group: null, advanced: false, isAddress: false, ...more,
})
const quality = (choices: string[], value: string | null = 'best') => setting('quality', 'Choice', { choices, default: value })
const subtitles = setting('subtitles', 'Choice', { choices: ['de', 'en'], multiple: true, visibleWhen: { key: 'quality', values: ['best'] } })

describe('a link that may be to a web page', () => {
  it("ends in no file's extension, or in a page's", () => {
    const links = ['https://example.test/news/a-story', 'https://example.test', 'http://example.test/watch.php?v=1', 'https://example.test/Video.HTML#t=1', 'https://example.test/v1.2/story/']
    expect(links.filter((link) => !mayBePage(link))).toEqual([])
    expect(['https://example.test/file.iso', 'https://example.test/film.mp4?token=1', 'magnet:?xt=urn:btih:abc', 'location://downloads/story', 'not a link'].filter(mayBePage)).toEqual([])
  })
})

describe("the form for a link's transfer", () => {
  it('sends what shows, and nothing that does not apply or is not chosen', () => {
    const drafts = inspectionDrafts([quality(['best', 'audio']), subtitles], null)
    expect(inspectionValues(drafts)).toEqual({ quality: 'best' })

    drafts[1]!.value = 'de,en'
    expect(inspectionValues(drafts)).toEqual({ quality: 'best', subtitles: 'de,en' })
    drafts[0]!.value = 'audio'
    expect(inspectionValues(drafts)).toEqual({ quality: 'audio' })
  })

  it('leaves a choice without a default to the settings until one is chosen', () => {
    const drafts = inspectionDrafts([quality(['best', '720p'], null)], null)
    expect(drafts[0]!.definition.choiceTitles[drafts[0]!.value]).toBe('Default')
    expect(inspectionValues(drafts)).toEqual({})
    drafts[0]!.value = '720p'
    expect(inspectionValues(drafts)).toEqual({ quality: '720p' })
  })

  it('sends nothing for a field that was emptied, but not for one that starts empty', () => {
    const chosen = (value: string | null) => ({ ...subtitles, default: value, visibleWhen: null })
    const drafts = inspectionDrafts([chosen('de,en')], null)
    expect(inspectionValues(drafts)).toEqual({ subtitles: 'de,en' })
    drafts[0]!.value = ''
    expect(inspectionValues(drafts)).toEqual({ subtitles: '' })
    expect(inspectionValues(inspectionDrafts([chosen(null), setting('from', 'Text')], null))).toEqual({})
  })

  it('sends what most leave as it is only where it was changed', () => {
    const drafts = inspectionDrafts([quality(['best', 'audio']), setting('name', 'Text', { default: '{title}', advanced: true }), setting('cover', 'Boolean', { default: 'true', advanced: true })], null)
    expect(inspectionValues(drafts)).toEqual({ quality: 'best' })
    drafts[2]!.value = 'false'
    expect(inspectionValues(drafts)).toEqual({ quality: 'best', cover: 'false' })
    drafts[1]!.value = ''
    expect(inspectionValues(drafts)).toEqual({ quality: 'best', cover: 'false', name: '' })
  })

  it('has no secret, and no choice with nothing to choose from', () => {
    expect(inspectionDrafts([setting('token', 'Secret'), quality([])], null)).toEqual([])
  })

  it('keeps what was chosen when the engine looks again, where it can still be chosen', () => {
    const before = inspectionDrafts([quality(['best', '1080p', '720p'])], null)
    before[0]!.value = '720p'
    expect(inspectionDrafts([quality(['best', '720p'])], null, before)[0]!.value).toBe('720p')
    expect(inspectionDrafts([quality(['best', '480p'])], null, before)[0]!.value).toBe('best')
    // What wasn't chosen follows the new default
    before[0]!.value = 'best'
    expect(inspectionDrafts([quality(['best', '480p'], '480p')], null, before)[0]!.value).toBe('480p')
  })
})

describe("what's chosen of a link's items", () => {
  const videos = { type: 'items' as const, key: 'videos', title: 'Videos', items: ['1', '2', '3'].map((id) => ({ id, title: id, facts: [], children: [], chosen: true, link: `https://example.test/${id}`, folder: 'A list' })), listSettings: ['playlist', 'first'], hasMore: false }
  const view: PluginView = { title: null, image: '', imageType: null, facts: [], blocks: [videos], refreshOn: [] }

  it('is sent with the fields, but not while all of them are', () => {
    const drafts = inspectionDrafts([quality(['best', 'audio'])], null)
    const chosen = itemsChoices(view)
    expect(inspectionValues(drafts, view, chosen)).toEqual({ quality: 'best' })
    chosen.videos = ['1', '3']
    expect(inspectionValues(drafts, view, chosen)).toEqual({ quality: 'best', videos: '1,3' })
    expect(itemsChoices(view, chosen)).toEqual({ videos: ['1', '3'] })
  })

  it("becomes a transfer for each, without what's about the list", () => {
    const drafts = inspectionDrafts([quality(['best', 'audio']), setting('playlist', 'Boolean', { default: 'true' }), setting('first', 'Number', { default: '100' })], null)
    drafts[0]!.value = 'audio'

    expect(transfersForEach('ytdlp', drafts, videos, ['1', '3'])).toEqual([
      { reference: 'https://example.test/1', title: '1', folder: 'A list', resolver: 'ytdlp', settings: { ytdlp: { quality: 'audio' } } },
      { reference: 'https://example.test/3', title: '3', folder: 'A list', resolver: 'ytdlp', settings: { ytdlp: { quality: 'audio' } } },
    ])
    expect(transfersForEach('ytdlp', drafts.slice(1), videos, ['2'])[0]!.settings).toBeUndefined()
    // What changes the list still can be chosen, such as the whole playlist
    expect(fieldsForEach(drafts, { ...view, refreshOn: ['playlist'] }, videos).map((draft) => draft.definition.key)).toEqual(['quality', 'playlist'])
  })

  it('must be something', () => {
    expect(nothingChosen(view, { videos: ['2'] })).toBeUndefined()
    expect(nothingChosen(view, { videos: [] })).toBe(videos)
  })
})

describe('how big what is chosen of a link is', () => {
  const size = (number: number) => [{ key: 'size', title: 'Size', kind: 'Bytes' as const, number, text: null }]
  const video = setting('quality', 'Choice', { default: '1080p', choices: ['1080p', 'best'], choiceFacts: { '1080p': size(52e6) } })

  it('is what its choices say, the largest of them, and nothing where none does', () => {
    expect(choiceSize(inspectionDrafts([video, setting('audio', 'Choice', { default: 'a', choices: ['a'], choiceFacts: { a: size(3e6) } })], null))).toBe(52e6)
    expect(choiceSize(inspectionDrafts([{ ...video, default: 'best' }], null))).toBeNull()
  })
})
