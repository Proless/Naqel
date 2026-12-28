import { describe, expect, it } from 'vitest'
import { linksOf } from './links'

const file = (name: string, ...links: [string, boolean][]) => ({ path: name, name, links: links.map(([link, isDirect]) => ({ link, isDirect })) })

describe('the links of a transfer', () => {
  it('has only the one it was added with where nothing else is known, or that is the direct one', () => {
    const only = [{ name: '', links: [{ link: 'https://a.test/1.iso', kind: 'original' }] }]
    expect(linksOf('https://a.test/1.iso', [])).toEqual(only)
    expect(linksOf('https://a.test/1.iso', [file('1.iso', ['https://a.test/1.iso', true])])).toEqual(only)
  })

  it('has those of one file together, from the original to the direct one', () => {
    const files = [file('a.iso', ['magnet:?xt=urn:btih:abc', false], ['https://host.test/d/1', false], ['https://s1.test/a.iso', true])]
    expect(linksOf('location://files/a.torrent', files)).toEqual([
      {
        name: '',
        links: [
          { link: 'location://files/a.torrent', kind: 'original' },
          { link: 'magnet:?xt=urn:btih:abc', kind: 'magnet' },
          { link: 'https://host.test/d/1', kind: 'via' },
          { link: 'https://s1.test/a.iso', kind: 'direct' },
        ],
      },
    ])
  })

  it('has those of several files by file, and no second magnet link for a torrent added by one', () => {
    const magnet: [string, boolean] = ['magnet:?xt=urn:btih:abc', false]
    expect(linksOf('magnet:?xt=urn:btih:ABC&tr=x', [file('1.mp3', magnet, ['https://s1.test/1', true]), file('2.mp3', magnet), file('3.mp3', magnet, ['https://s1.test/3', true])])).toEqual([
      { name: '', links: [{ link: 'magnet:?xt=urn:btih:ABC&tr=x', kind: 'original' }] },
      { name: '1.mp3', links: [{ link: 'https://s1.test/1', kind: 'direct' }] },
      { name: '3.mp3', links: [{ link: 'https://s1.test/3', kind: 'direct' }] },
    ])
  })
})
