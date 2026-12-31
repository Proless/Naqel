import { describe, expect, it } from 'vitest'
import { iconFor, nameOf, notAdded, totalSize, withItems, type NewItem } from './new-transfers'

const folder: NewItem = { source: 'location://inbox/my%20photos/', file: { name: 'my photos', uri: 'location://inbox/my%20photos/', isFolder: true, size: null } }

describe('what is in New', () => {
  it('has each once, in the order they came', () => {
    const a = { source: 'https://a.test/a.iso' }
    const again = { source: 'https://a.test/a.iso', problem: { error: 'No' } }
    expect(withItems([a], [folder, again])).toEqual([a, folder])
  })

  it('is called what its file or its link says', () => {
    expect(nameOf(folder)).toBe('my photos')
    expect(nameOf({ source: 'https://a.test/my%20films.zip?x=1' })).toBe('my films.zip')
    expect(nameOf({ source: 'https://a.test/' })).toBe('a.test')
    expect(nameOf({ source: 'magnet:?xt=urn:btih:abc&dn=An+album' })).toBe('An album')
    expect(nameOf({ source: 'magnet:?xt=urn:btih:abc' })).toBe('Magnet link (ABC)')
  })

  it('has an icon for what it is, or a link’s', () => {
    expect(iconFor(folder)).toBe('i-lucide-folder')
    expect(iconFor({ source: 'https://a.test/films.zip' })).toBe('i-lucide-file-archive')
    expect(iconFor({ source: 'https://a.test/data.parquet' })).toBe('i-lucide-file')
    expect(iconFor({ source: 'https://a.test/watch' })).toBe('i-lucide-link')
    expect(iconFor({ source: 'magnet:?xt=urn:btih:abc&dn=films.zip' })).toBe('i-lucide-link')
  })

  it('has a size together once that of each is known', () => {
    expect(totalSize([1, 2, 0])).toBe(3)
    expect(totalSize([1, null])).toBeNull()
    expect(totalSize([])).toBeNull()
  })
})

describe('what of New could not be added', () => {
  const one = (source: string) => ({ item: { source }, transfers: [{ source }] })
  const list = { item: { source: 'list' }, transfers: [{ source: 'a' }, { source: 'b' }] }

  it('is each that failed, and why', () => {
    expect(notAdded([one('x'), { item: folder, transfers: [{ source: folder.source }] }], [{}, { error: 'Why', code: 'UnsupportedLink' }])).toEqual([
      { ...folder, problem: { error: 'Why', code: 'UnsupportedLink' } },
    ])
    expect(notAdded([one('x')], [{}])).toEqual([])
  })

  it('is a list itself where none of it was added, and otherwise those of it that failed', () => {
    expect(notAdded([list, one('x')], [{ error: 'No' }, { error: 'Neither' }, {}])).toEqual([{ source: 'list', problem: { error: 'No' } }])
    expect(notAdded([one('x'), list], [{}, {}, { error: 'Not b' }])).toEqual([{ source: 'b', problem: { error: 'Not b' } }])
    // Nothing chosen of it
    expect(notAdded([{ item: { source: 'list' }, transfers: [] }, one('x')], [{ error: 'No' }])).toEqual([{ source: 'x', problem: { error: 'No' } }])
  })
})
