import { describe, expect, it } from 'vitest'
import { pluginPagePath, pluginSettingsPath, pluginSlugs, slugOf } from './addresses'

describe('the addresses', () => {
  it('have names in lowercase, with hyphens between their words', () => {
    expect(['yt-dlp', 'HTTP', 'Real-Debrid', '  Größe & Co. ', 'Été 2026', 'أفلام'].map(slugOf)).toEqual(['yt-dlp', 'http', 'real-debrid', 'gro-e-co', 'ete-2026', ''])
  })

  it('have a plugin by its name, and by its id where names are the same or fit no address', () => {
    const plugins = [
      { id: 'Naqel.Plugin.YtDlp', name: 'yt-dlp' },
      { id: 'One.Feeds', name: 'Feeds' },
      { id: 'Other.Feeds', name: 'feeds' },
      { id: 'Some.Films', name: 'أفلام' },
    ]
    expect([...pluginSlugs(plugins).values()]).toEqual(['yt-dlp', 'one-feeds', 'other-feeds', 'some-films'])
    expect(pluginSettingsPath('yt-dlp')).toBe('/settings/plugins/yt-dlp')
    expect(pluginPagePath('yt-dlp', 'a/page?')).toBe('/pages/yt-dlp/a%2Fpage%3F')
  })
})
