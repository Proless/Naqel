import { describe, expect, it } from 'vitest'
import { canSwitch, catalogQueryFor, entrySummary, packageAction, pluginBadge, restartNeeded, withSettingsPages, type EntryKind, type PluginInfo, type PluginPackage } from './plugins'

const plugin = (more: Partial<PluginInfo> = {}): PluginInfo => ({
  id: 'Naqel.Plugin.Http',
  name: 'HTTP',
  version: '1.0.0',
  description: null,
  authors: null,
  builtIn: false,
  status: 'Loaded',
  problem: null,
  problemKey: null,
  problemArguments: null,
  pendingVersion: null,
  pendingRemoval: false,
  entryKinds: [],
  hasSettings: false,
  ...more,
})
const found = (version: string, compatible = true): PluginPackage => ({
  id: 'naqel.plugin.http',
  version,
  title: 'HTTP',
  description: null,
  authors: null,
  source: '/app/feed',
  compatible,
})

describe('plugins', () => {
  it('need a restart while one installs, updates or is removed', () => {
    expect(restartNeeded([plugin()])).toBe(false)
    expect(restartNeeded([plugin(), plugin({ status: 'Pending' })])).toBe(true)
    expect(restartNeeded([plugin({ pendingVersion: '2.0.0' })])).toBe(true)
    expect(restartNeeded([plugin({ pendingRemoval: true })])).toBe(true)
    expect(restartNeeded([plugin({ status: 'Failed' })])).toBe(false)
  })

  it('say what waits for a restart, or that they did not load', () => {
    expect(pluginBadge(plugin())).toBeNull()
    expect(pluginBadge(plugin({ status: 'Pending', pendingVersion: '1.0.0' }))?.label).toBe('Installs on restart')
    expect(pluginBadge(plugin({ pendingVersion: '2.0.0' }))?.label).toBe('Updates to 2.0.0 on restart')
    expect(pluginBadge(plugin({ pendingRemoval: true, pendingVersion: '2.0.0' }))?.label).toBe('Removed on restart')
    expect(pluginBadge(plugin({ status: 'Failed' }))).toEqual({ label: 'Failed to load', color: 'error' })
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
  const setting = (key: string, kind: 'Text' | 'Secret') => ({ key, title: key, kind, description: null, default: null, choices: [], choiceTitles: {}, shownWhen: null, required: false })
  const webhook: EntryKind = { kind: 'webhook', title: 'Webhook', description: null, settings: [setting('url', 'Text'), setting('token', 'Secret')] }
  const entry = (settings: Record<string, string>) => ({ id: 'e1', kind: 'webhook', name: 'Home', settings, secrets: [] })

  it('is its first setting, such as the URL, unless that is empty or a secret', () => {
    expect(entrySummary(webhook, entry({ url: 'https://hooks.example.com/' }))).toBe('https://hooks.example.com/')
    expect(entrySummary(webhook, entry({}))).toBeNull()
    expect(entrySummary({ ...webhook, settings: [setting('token', 'Secret')] }, entry({ token: 'never sent' }))).toBeNull()
  })
})
