import { afterEach, describe, expect, it } from 'vitest'
import { i18n } from '.'
import { keyed, pluginWords, word, wordSetting } from './words'

const fsi = '⁨'
const pdi = '⁩'

// ADR-0028: what a plugin says, from its catalog in the UI's language, else Naqel's own words for what's built in,
// else the English it sent
describe("the plugins' words", () => {
  afterEach(() => {
    pluginWords.value = {}
    i18n.global.locale.value = 'en'
  })

  it("are its catalog's where it has the key, and its English where not", () => {
    pluginWords.value = { torrents: { 'settings.port.title': 'Port (de)', 'engines.bittorrent.title': 'Bittorrent' } }

    expect(word('torrents', 'settings.port.title', 'Port')).toBe('Port (de)')
    expect(word('torrents', 'settings.dht.title', 'DHT')).toBe('DHT')
    expect(word('other', 'settings.port.title', 'Port')).toBe('Port')
    expect(word(null, 'settings.port.title', 'Port')).toBe('Port')
  })

  it("are Naqel's own words for what it builds in, which no plugin brings", () => {
    i18n.global.locale.value = 'de'

    expect(word(null, 'engines.naqel.title', 'Direct')).toBe('Direkt')
    expect(word(null, 'storageKinds.folder.title', 'Folder')).toBe('Ordner')
    expect(word(undefined, 'engines.elsewhere.title', 'Elsewhere')).toBe('Elsewhere')
  })

  it('are ICU, counting a number the plugin sent as text, and keeping its text whole right to left', () => {
    i18n.global.locale.value = 'ar'
    pluginWords.value = { cloud: { 'errors.quota': '{count, plural, one {ملف واحد} two {ملفان} few {# ملفات} many {# ملفًا} other {# ملف}} في {folder}', broken: '{oops' } }

    expect(keyed('cloud', 'errors.quota', 'Over quota', { count: '2', folder: 'photos/' })).toBe(`ملفان في ${fsi}photos/${pdi}`)
    // A message that isn't ICU, and a message with no key, show the English
    expect(word('cloud', 'broken', 'English')).toBe('English')
    expect(keyed('cloud', null, 'Over quota')).toBe('Over quota')
  })

  it("word a setting's title and description, leaving one without a description so", () => {
    pluginWords.value = { torrents: { 'settings.port.title': 'Der Port', 'settings.port.description': 'Wohin Peers verbinden' } }

    const port = wordSetting({ key: 'port', title: 'Port', description: 'Where peers connect', kind: 'Number' }, 'torrents', 'settings')
    const dht = wordSetting({ key: 'dht', title: 'DHT', description: null, kind: 'Boolean' }, 'torrents', 'settings')

    expect(port).toEqual({ key: 'port', title: 'Der Port', description: 'Wohin Peers verbinden', kind: 'Number' })
    expect(dht).toEqual({ key: 'dht', title: 'DHT', description: null, kind: 'Boolean' })
  })
})
