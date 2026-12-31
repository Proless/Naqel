import { describe, expect, it } from 'vitest'
import { readFileSync } from 'node:fs'
import { join } from 'node:path'
import { byCategory, canSwitch, catalogQueryFor, entryActions, entrySummary, packageAction, pluginBadge, pluginCategories, pluginsToOffer, restartNeeded, settingsSections, withSettingsPages, type EntryKind, type PluginAction, type PluginInfo, type PluginPackage } from './plugins'

const plugin = (more: Partial<PluginInfo> = {}): PluginInfo => ({
  id: 'Naqel.Plugin.Http',
  name: 'HTTP',
  version: '1.0.0',
  description: null,
  authors: null,
  homePage: null,
  license: null,
  category: null,
  uses: [],
  builtIn: false,
  official: false,
  local: false,
  status: 'Loaded',
  problem: null,
  problemKey: null,
  problemArguments: null,
  unresponsive: false,
  lastFault: null,
  pendingVersion: null,
  pendingRemoval: false,
  entryKinds: [],
  hasSettings: false,
  settingGroups: [],
  actions: [],
  pages: [],
  ...more,
})
const found = (version: string, compatible = true): PluginPackage => ({
  id: 'naqel.plugin.http',
  version,
  title: 'HTTP',
  description: null,
  authors: null,
  owners: [],
  verified: false,
  official: true,
  newPublisher: false,
  replacesAnother: false,
  homePage: null,
  license: null,
  licensePage: null,
  category: null,
  uses: [],
  source: '/app/feed',
  included: false,
  compatible,
})

describe('the plugins offered at the first start', () => {
  it("are Naqel's own and those in a folder, that fit and aren't there, never a stranger's", () => {
    const from = (id: string, more: Partial<PluginPackage>) => ({ ...found('1.0.0'), id, official: false, source: 'https://api.nuget.org/v3/index.json', ...more })
    const packages = [
      from('own', { official: true }),
      from('stranger', {}),
      from('folder', { source: '/plugins' }),
      from('share', { source: 'D:\\plugins' }),
      from('unfit', { official: true, compatible: false }),
      from('there', { official: true }),
    ]

    expect(pluginsToOffer(packages, [plugin({ id: 'There' })]).map((each) => each.id)).toEqual(['own', 'folder', 'share'])
  })
})

describe('plugins', () => {
  it('are grouped by category in its order, those with none or an unknown one last, and no category without any', () => {
    const groups = byCategory([
      plugin({ id: 'a', category: 'teleport' }),
      plugin({ id: 'b', category: 'storage' }),
      plugin({ id: 'c', category: null }),
      plugin({ id: 'd', category: 'protocol' }),
      plugin({ id: 'e', category: 'storage' }),
    ])
    expect(groups.map((group) => [group.title, group.plugins.map((each) => each.id)])).toEqual([
      ['Protocols', ['d']],
      ['Storage', ['b', 'e']],
      ['Uncategorized', ['a', 'c']],
    ])
    expect(byCategory([])).toEqual([])
  })

  it('have the categories a plugin can be built with', () => {
    const targets = readFileSync(join(__dirname, '../../../../Libraries/Naqel.Plugins/build/Naqel.Plugins.targets'), 'utf8')
    expect(pluginCategories.join(';')).toBe(/<NaqelPluginCategories>(.+)<\/NaqelPluginCategories>/.exec(targets)?.[1])
  })

  it('need a restart while one installs, updates or is removed', () => {
    expect(restartNeeded([plugin()])).toBe(false)
    expect(restartNeeded([plugin(), plugin({ status: 'Pending' })])).toBe(true)
    expect(restartNeeded([plugin({ pendingVersion: '2.0.0' })])).toBe(true)
    expect(restartNeeded([plugin({ pendingRemoval: true })])).toBe(true)
    expect(restartNeeded([plugin({ status: 'Failed' })])).toBe(false)
  })

  it('say what waits for a restart, that they did not load, or that they do not respond', () => {
    expect(pluginBadge(plugin())).toBeNull()
    expect(pluginBadge(plugin({ status: 'Pending', pendingVersion: '1.0.0' }))?.label).toBe('Installs on restart')
    expect(pluginBadge(plugin({ pendingVersion: '2.0.0' }))?.label).toBe('Updates to 2.0.0 on restart')
    expect(pluginBadge(plugin({ pendingRemoval: true, pendingVersion: '2.0.0' }))?.label).toBe('Removed on restart')
    expect(pluginBadge(plugin({ status: 'Failed' }))).toEqual({ label: 'Failed to load', color: 'error' })
    expect(pluginBadge(plugin({ unresponsive: true }))).toEqual({ label: 'Not responding', color: 'warning' })
    expect(pluginBadge(plugin({ status: 'Disabled' }))).toEqual({ label: 'Disabled', color: 'neutral' })
  })

  it('can be turned off and on when installed, unless they wait for a restart', () => {
    expect(canSwitch(plugin())).toBe(true)
    expect(canSwitch(plugin({ status: 'Disabled' }))).toBe(true)
    expect(canSwitch(plugin({ status: 'Failed' }))).toBe(true)
    expect(canSwitch(plugin({ status: 'Pending' }))).toBe(false)
    expect(canSwitch(plugin({ builtIn: true }))).toBe(false)
  })

  it('have a settings page when loaded with settings of their own, by name', () => {
    const plugins = [
      plugin({ id: 'webhook', name: 'Webhook', hasSettings: true }),
      plugin({ id: 'webdav', name: 'WebDAV' }),
      plugin({ id: 'off', name: 'Gotify', hasSettings: true, status: 'Disabled' }),
      plugin({ id: 'torrent', name: 'BitTorrent', hasSettings: true }),
      plugin({ id: 'ntfy', name: 'ntfy', hasSettings: true }),
    ]
    expect(withSettingsPages(plugins, 'en').map((each) => each.id)).toEqual(['torrent', 'ntfy', 'webhook'])
  })

  it('offer what the catalog found to install, to update, or not again', () => {
    expect(packageAction(found('1.0.0'), [])).toEqual({ label: 'Install', enabled: true })
    expect(packageAction(found('1.0.0', false), [])).toEqual({ label: 'Install', enabled: false })
    expect(packageAction(found('1.0.0'), [plugin()])).toEqual({ label: 'Installed', enabled: false })
    expect(packageAction(found('2.0.0'), [plugin()])).toEqual({ label: 'Update', enabled: true })
    // Someone else's with the same id is no version of the one installed
    expect(packageAction({ ...found('1.0.0'), replacesAnother: true }, [plugin()])).toEqual({ label: 'Install', enabled: true })
    expect(packageAction(found('2.0.0'), [plugin({ pendingVersion: '2.0.0' })])).toEqual({ label: 'Installed', enabled: false })
  })
})

describe('what the catalog is searched for, for a link nothing handles', () => {
  it.each([
    ['ftp://example.test/a.iso', 'ftp'],
    ['magnet:?xt=urn:btih:abc', 'magnet'],
    ['HTTPS://example.test/', 'http'],
    ['ftps://example.test/', 'ftp'],
    ['webdavs://dav.example.test/', 'webdav'],
    ['  sftp://example.test/  ', 'sftp'],
    ['s3://bucket/key', 's3'],
  ])('%s is searched as %s', (link, query) => expect(catalogQueryFor(link)).toBe(query))

  it("is nothing for what isn't a link", () => {
    expect(catalogQueryFor('example.test/a.iso')).toBeNull()
    expect(catalogQueryFor('')).toBeNull()
  })
})

describe('what an entry of a plugin shows under its name', () => {
  const setting = (key: string, kind: 'Text' | 'Secret' | 'Choice') => ({ key, title: key, kind, description: null, default: null, choices: [], choiceTitles: {}, choiceFacts: {}, multiple: false, visibleWhen: null, required: false, multiline: false, group: null, advanced: false, isAddress: false })
  const webhook: EntryKind = { kind: 'webhook', title: 'Webhook', description: null, settings: [setting('url', 'Text'), setting('token', 'Secret')] }
  const entry = (settings: Record<string, string>) => ({ id: 'e1', kind: 'webhook', name: 'Home', settings, secrets: [] })

  it('is its first setting, such as the URL, unless that is empty or a secret', () => {
    expect(entrySummary(webhook, entry({ url: 'https://hooks.example.com/' }))).toBe('https://hooks.example.com/')
    expect(entrySummary(webhook, entry({}))).toBeNull()
    const quality = { ...setting('quality', 'Choice'), choiceTitles: { audio: 'Audio only' } }
    expect(['audio', '720p'].map((value) => entrySummary({ ...webhook, settings: [quality] }, entry({ quality: value })))).toEqual(['Audio only', '720p'])
    expect(entrySummary({ ...webhook, settings: [setting('token', 'Secret')] }, entry({ token: 'never sent' }))).toBeNull()
  })
})

describe('the sections of a plugin\'s settings page', () => {
  const draft = (key: string, group: string | null = null) => ({ definition: { key, group } })
  const action = (key: string, more: Partial<PluginAction> = {}): PluginAction => ({ key, title: key, description: null, entryKind: null, group: null, ...more })
  const seeding = { key: 'seeding', title: 'Seeding', description: null }
  const network = { key: 'network', title: 'Network', description: null }
  const keys = (sections: ReturnType<typeof settingsSections<ReturnType<typeof draft>>>) =>
    sections.map((section) => [section.group?.key ?? null, section.drafts.map((each) => each.definition.key), section.actions.map((each) => each.key)])

  it('are first the settings in no group, then each group\'s in the order the plugin added them, each with its actions', () => {
    const plugin_ = plugin({ settingGroups: [network, seeding], actions: [action('test'), action('probe', { group: 'network' })] })
    expect(keys(settingsSections(plugin_, [draft('ratio', 'seeding'), draft('url'), draft('port', 'network')]))).toEqual([
      [null, ['url'], ['test']],
      ['network', ['port'], ['probe']],
      ['seeding', ['ratio'], []],
    ])
  })

  it('leave out a group with nothing in it, and put what names a group the plugin never added with those in none', () => {
    const plugin_ = plugin({ settingGroups: [network, seeding], actions: [action('lost', { group: 'nowhere' })] })
    expect(keys(settingsSections(plugin_, [draft('ratio', 'seeding'), draft('odd', 'nowhere')]))).toEqual([
      [null, ['odd'], ['lost']],
      ['seeding', ['ratio'], []],
    ])
  })

  it('always start with the plugin\'s own, even empty, and never show an entry\'s action', () => {
    const plugin_ = plugin({ settingGroups: [seeding], actions: [action('test', { entryKind: 'webhook' })] })
    expect(keys(settingsSections(plugin_, [draft('ratio', 'seeding')]))).toEqual([
      [null, [], []],
      ['seeding', ['ratio'], []],
    ])
  })
})

describe('the actions on a kind of entry', () => {
  it('are those the plugin has for that kind', () => {
    const test: PluginAction = { key: 'test', title: 'Send a test', description: null, entryKind: 'webhook', group: null }
    const own: PluginAction = { ...test, key: 'own', entryKind: null }
    expect(entryActions(plugin({ actions: [own, test] }), 'webhook')).toEqual([test])
    expect(entryActions(plugin({ actions: [own, test] }), 'other')).toEqual([])
    expect(entryActions(undefined, 'webhook')).toEqual([])
  })
})
