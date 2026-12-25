import { afterEach, describe, expect, it } from 'vitest'
import { pluginMessages } from '../i18n/plugins'
import { pagePath, pagePrefix, pagesOf, type PluginPage } from './pages'
import type { PluginInfo } from './plugins'

const page = (key: string, more: Partial<PluginPage> = {}): PluginPage => ({ key, title: key, icon: 'Search', description: null, live: false, ...more })
const plugin = (id: string, name: string, pages: PluginPage[], more: Partial<PluginInfo> = {}): PluginInfo => ({
  id, name, version: '1.0.0', description: null, authors: null, category: null, builtIn: false, status: 'Loaded', problem: null, problemKey: null, problemArguments: null,
  pendingVersion: null, pendingRemoval: false, entryKinds: [], hasSettings: false, settingGroups: [], actions: [], pages, ...more,
})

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

  it('are at addresses of their own, whatever their keys are, and word their fields and buttons under their keys', () => {
    expect(pagePath('A plugin', 'a/page?')).toBe('/pages/A%20plugin/a%2Fpage%3F')
    expect(pagePrefix('search')).toBe('pages.search')
  })
})
