import { afterEach, describe, expect, it } from 'vitest'
import { i18n } from '.'
import { pluginMessages, translatePlugin, translatePluginMessage, translateSetting } from './plugins'

const fsi = '⁨'
const pdi = '⁩'

// What a plugin says, from its catalog in the UI's language, else Naqel's own messages for what's built in,
// else the English it sent
describe("the plugins' translations", () => {
  afterEach(() => {
    pluginMessages.value = {}
    i18n.global.locale.value = 'en'
  })

  it("are its catalog's where it has the key, and its English where not", () => {
    pluginMessages.value = { torrents: { 'settings.port.title': 'Port (de)', 'engines.bittorrent.title': 'Bittorrent' } }

    expect(translatePlugin('torrents', 'settings.port.title', 'Port')).toBe('Port (de)')
    expect(translatePlugin('torrents', 'settings.dht.title', 'DHT')).toBe('DHT')
    expect(translatePlugin('other', 'settings.port.title', 'Port')).toBe('Port')
    expect(translatePlugin(null, 'settings.port.title', 'Port')).toBe('Port')
  })

  it("are Naqel's own messages for what it builds in, which no plugin brings", () => {
    i18n.global.locale.value = 'de'

    expect(translatePlugin(null, 'engines.naqel.title', 'Direct')).toBe('Direkt')
    expect(translatePlugin(null, 'storageKinds.folder.title', 'Folder')).toBe('Ordner')
    expect(translatePlugin(undefined, 'engines.elsewhere.title', 'Elsewhere')).toBe('Elsewhere')
  })

  it("are Naqel's own for why a transfer waits, whatever plugin's engine runs it", () => {
    i18n.global.locale.value = 'de'

    expect(translatePluginMessage('torrents', 'naqel.locations.missing', 'English', { backend: 'nas:/films', name: 'Filme' })).toBe(
      'Speicherort Filme ist nicht verfügbar: nas:/films ist nicht eingehängt',
    )
  })

  it('write the sizes of what a transfer has no room for as sizes are elsewhere', () => {
    const sizes = { needed: '12400000000', available: '950000000' }

    expect(translatePluginMessage('torrents', 'naqel.workFolder.full', 'English', sizes)).toBe('Waiting for space in the work folder: 12.4 GB needed, 950 MB available')
    i18n.global.locale.value = 'de'
    expect(translatePluginMessage(null, 'naqel.disk.full', 'English', sizes)).toBe('Warten auf Speicherplatz: 12,4 GB erforderlich, 950 MB verfügbar')
    expect(translatePluginMessage(null, 'naqel.workFolder.tooLarge', 'English', { needed: '12400000000', most: '10000000000' })).toBe(
      'Nicht genügend Speicherplatz im Arbeitsordner: 12,4 GB erforderlich, höchstens 10 GB möglich',
    )
    // The folder's other messages have none
    expect(translatePluginMessage(null, 'naqel.workFolder.notFound', 'English', { path: '/work' })).toBe('Arbeitsordner /work ist nicht vorhanden')
  })

  it('are ICU, counting a number the plugin sent as text, and keeping its text whole right to left', () => {
    i18n.global.locale.value = 'ar'
    pluginMessages.value = { cloud: { 'errors.quota': '{count, plural, one {ملف واحد} two {ملفان} few {# ملفات} many {# ملفًا} other {# ملف}} في {folder}', broken: '{oops' } }

    expect(translatePluginMessage('cloud', 'errors.quota', 'Over quota', { count: '2', folder: 'photos/' })).toBe(`ملفان في ${fsi}photos/${pdi}`)
    // A message that isn't ICU, and a message with no key, show the English
    expect(translatePlugin('cloud', 'broken', 'English')).toBe('English')
    expect(translatePluginMessage('cloud', null, 'Over quota')).toBe('Over quota')
  })

  it("translate a setting's title and description, leaving one without a description so", () => {
    pluginMessages.value = { torrents: { 'settings.port.title': 'Der Port', 'settings.port.description': 'Wohin Peers verbinden' } }

    const port = translateSetting({ key: 'port', title: 'Port', description: 'Where peers connect', kind: 'Number' }, 'torrents', 'settings')
    const dht = translateSetting({ key: 'dht', title: 'DHT', description: null, kind: 'Boolean' }, 'torrents', 'settings')

    expect(port).toEqual({ key: 'port', title: 'Der Port', description: 'Wohin Peers verbinden', kind: 'Number' })
    expect(dht).toEqual({ key: 'dht', title: 'DHT', description: null, kind: 'Boolean' })
  })

  it("translate a choice's title, or show the English the plugin gave, or else the value", () => {
    pluginMessages.value = { hooks: { 'entryKinds.webhook.settings.authentication.choices.bearer': 'Bearer-Token' } }

    const authentication = translateSetting(
      { key: 'authentication', title: 'Authentication', description: null, choices: ['none', 'bearer', 'odd'], choiceTitles: { none: 'None', bearer: 'Bearer token' } },
      'hooks',
      'entryKinds.webhook.settings',
    )

    expect(authentication.choiceTitles).toEqual({ none: 'None', bearer: 'Bearer-Token', odd: 'odd' })
  })
})
