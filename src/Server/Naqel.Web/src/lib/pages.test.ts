import { afterEach, describe, expect, it } from 'vitest'
import { pluginMessages } from '../i18n/plugins'
import { pagePrefix, pagesOf, type PluginPage } from './pages'
import type { PluginInfo } from './plugins'

const page = (key: string, more: Partial<PluginPage> = {}): PluginPage => ({ key, title: key, icon: 'Search', description: null, live: false, service: null, ...more })
const plugin = (id: string, name: string, pages: PluginPage[], more: Partial<PluginInfo> = {}): PluginInfo => ({
  id, name, version: '1.0.0', description: null, authors: null, homePage: null, license: null, category: null, uses: [], builtIn: false, official: false, local: false, status: 'Loaded', problem: null, problemKey: null, problemArguments: null, unresponsive: false, lastFault: null,
  pendingVersion: null, pendingRemoval: false, entryKinds: [], hasSettings: false, settingGroups: [], actions: [], pages, ...more,
})

afterEach(() => {
  pluginMessages.value = {}
})

describe("the plugins' pages", () => {
  it('are those of the plugins loaded, by their names, each one in the order its plugin added them, in its words', () => {
    pluginMessages.value = { 'Naqel.Plugin.Example': { 'pages.search.title': 'Videos suchen', 'pages.search.description': 'Auf YouTube' } }
    const plugins = [
      plugin('Naqel.Plugin.Example', 'Example', [page('search', { title: 'Search videos', description: 'On YouTube' }), page('feed', { icon: 'Feed', live: true })]),
      plugin('Naqel.Plugin.Off', 'Another', [page('search')], { status: 'Disabled' }),
      plugin('Naqel.Plugin.Http', 'HTTP', []),
      plugin('Naqel.Plugin.Feeds', 'Feeds', [page('news', { icon: 'Page' })]),
    ]

    expect(pagesOf(plugins, 'en').map((each) => [each.pluginId, each.key, each.title, each.description, each.icon, each.live, each.to])).toEqual([
      ['Naqel.Plugin.Example', 'search', 'Videos suchen', 'Auf YouTube', 'i-lucide-search', false, '/pages/example/search'],
      ['Naqel.Plugin.Example', 'feed', 'feed', null, 'i-lucide-rss', true, '/pages/example/feed'],
      ['Naqel.Plugin.Feeds', 'news', 'news', null, 'i-lucide-file-text', false, '/pages/feeds/news'],
    ])
  })

  it('word their fields and buttons under their keys', () => {
    expect(pagePrefix('search')).toBe('pages.search')
  })
})
