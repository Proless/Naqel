import { afterEach, describe, expect, it } from 'vitest'
import { pluginMessages } from '../i18n/plugins'
import { actionTitle, defaultAction, pageDrafts, pagePath, pagesOf, pageValues, type PluginPage } from './pages'
import type { PluginInfo } from './plugins'
import type { SettingDefinition } from './settings'
import type { PluginView, ViewBlock } from './views'

const page = (key: string, more: Partial<PluginPage> = {}): PluginPage => ({ key, title: key, icon: 'Search', description: null, live: false, ...more })
const plugin = (id: string, name: string, pages: PluginPage[], more: Partial<PluginInfo> = {}): PluginInfo => ({
  id, name, version: '1.0.0', description: null, authors: null, builtIn: false, status: 'Loaded', problem: null, problemKey: null, problemArguments: null,
  pendingVersion: null, pendingRemoval: false, entryKinds: [], hasSettings: false, settingGroups: [], actions: [], pages, ...more,
})
const setting = (key: string, more: Partial<SettingDefinition> = {}): SettingDefinition => ({
  key, title: key, kind: 'Text', description: null, default: null, choices: [], choiceTitles: {}, choiceFacts: {}, multiple: false, shownWhen: null, required: false, multiline: false, group: null, ...more,
})
const view = (blocks: ViewBlock[]): PluginView => ({ title: null, image: '', imageType: null, facts: [], blocks, refreshOn: [] })

afterEach(() => {
  pluginMessages.value = {}
})

describe("the plugins' pages", () => {
  it('are those of the plugins loaded, by their names, each one in the order its plugin added them, in its words', () => {
    pluginMessages.value = { 'Naqel.Plugin.YtDlp': { 'pages.search.title': 'Videos suchen', 'pages.search.description': 'Auf YouTube' } }
    const plugins = [
      plugin('Naqel.Plugin.YtDlp', 'yt-dlp', [page('search', { title: 'Search videos', description: 'On YouTube' }), page('feed', { icon: 'Feed', live: true })]),
      plugin('Naqel.Plugin.Off', 'Another', [page('search')], { status: 'Disabled' }),
      plugin('Naqel.Plugin.Http', 'HTTP', []),
      plugin('Naqel.Plugin.Feeds', 'Feeds', [page('news', { icon: 'Page' })]),
    ]

    expect(pagesOf(plugins, 'en').map((each) => [each.pluginId, each.key, each.title, each.description, each.icon, each.live, each.to])).toEqual([
      ['Naqel.Plugin.Feeds', 'news', 'news', null, 'i-lucide-file-text', false, '/pages/Naqel.Plugin.Feeds/news'],
      ['Naqel.Plugin.YtDlp', 'search', 'Videos suchen', 'Auf YouTube', 'i-lucide-search', false, '/pages/Naqel.Plugin.YtDlp/search'],
      ['Naqel.Plugin.YtDlp', 'feed', 'feed', null, 'i-lucide-rss', true, '/pages/Naqel.Plugin.YtDlp/feed'],
    ])
  })

  it('are at addresses of their own, whatever their keys are', () => {
    expect(pagePath('A plugin', 'a/page?')).toBe('/pages/A%20plugin/a%2Fpage%3F')
  })

  it("word their buttons as their pages' own", () => {
    pluginMessages.value = { 'Naqel.Plugin.YtDlp': { 'pages.search.actions.download.title': 'Herunterladen' } }
    expect(actionTitle('Naqel.Plugin.YtDlp', 'search', { key: 'download', title: 'Download', kind: 'Secondary' })).toBe('Herunterladen')
    expect(actionTitle('Naqel.Plugin.YtDlp', 'other', { key: 'download', title: 'Download', kind: 'Secondary' })).toBe('Download')
  })

  it('press their first primary button for Enter, in a group too', () => {
    const search = { key: 'search', title: 'Search', kind: 'Primary' as const }
    expect(defaultAction(view([{ type: 'actions', actions: [{ key: 'clear', title: 'Clear', kind: 'Secondary' }] }]))).toBeUndefined()
    expect(
      defaultAction(view([{ type: 'actions', actions: [{ key: 'clear', title: 'Clear', kind: 'Secondary' }] }, { type: 'group', key: 'find', title: 'Find', blocks: [{ type: 'actions', actions: [search] }] }])),
    ).toEqual(search)
    expect(defaultAction(null)).toBeUndefined()
  })
})

describe("a page's fields", () => {
  it('are in its words, and keep what was typed when the page answers again, where it can still be', () => {
    pluginMessages.value = { 'Naqel.Plugin.YtDlp': { 'pages.search.fields.query.title': 'Suchen nach' } }
    const first = pageDrafts([setting('query'), setting('count', { kind: 'Number', default: '20' })], 'Naqel.Plugin.YtDlp', 'search')
    expect(first.map((draft) => [draft.definition.title, draft.value])).toEqual([
      ['Suchen nach', ''],
      ['count', '20'],
    ])

    first[0]!.value = 'cats'
    first[1]!.value = '30'
    const again = pageDrafts([setting('query', { default: 'dogs' }), setting('count', { kind: 'Number', default: '20' })], 'Naqel.Plugin.YtDlp', 'search', first)
    expect(again.map((draft) => draft.value)).toEqual(['cats', '30'])
    // What wasn't typed follows the page, and what can't be any more doesn't stay
    const later = pageDrafts([setting('query', { default: 'dogs' }), setting('count', { kind: 'Number', default: '20' })], 'Naqel.Plugin.YtDlp', 'search', [
      { ...first[0]!, value: '' },
      { ...first[1]!, value: 'many' },
    ])
    expect(later.map((draft) => draft.value)).toEqual(['dogs', '20'])
  })

  it("are sent with what's chosen of its items, every block's, even all of it", () => {
    const drafts = pageDrafts([setting('query'), setting('empty')], null, 'search')
    drafts[0]!.value = 'cats'
    const items = view([{ type: 'items', key: 'videos', title: 'Videos', items: [{ id: '1', title: 'One', facts: [], children: [], chosen: true }] }])
    expect(pageValues(drafts, items, { videos: ['1'] })).toEqual({ query: 'cats', videos: '1' })
    expect(pageValues(drafts, items, {})).toEqual({ query: 'cats', videos: '' })
  })
})
