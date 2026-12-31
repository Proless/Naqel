import { describe, expect, it } from 'vitest'
import { cleanFolder, destinationIn, placeOf, recentFolders } from './destinations'

describe('a destination in a location', () => {
  it('is the location and the folder in it, and back again', () => {
    expect(placeOf('location://media/')).toEqual({ name: 'media', location: 'location://media/', folder: '' })
    expect(placeOf('location://media/My%20Films/2026%231/')).toEqual({ name: 'media', location: 'location://media/', folder: 'My Films/2026#1' })
    expect(destinationIn('media', '')).toBe('location://media/')
    expect(destinationIn('media', 'My Films/2026#1')).toBe('location://media/My%20Films/2026%231/')
    for (const folder of ['films', 'أفلام/50%', "it's (new)?", 'a+b&c']) expect(placeOf(destinationIn('media', folder))?.folder).toBe(folder)
  })

  it('is none of a link, a folder of the computer, or nothing', () => {
    for (const other of ['https://dav.example.test/files/', 'file:///home/me/', 'media', 'location://media/%zz/', '', null, undefined]) expect(placeOf(other)).toBeNull()
  })

  it('takes a folder as it is typed, never out of the location', () => {
    expect(cleanFolder(' /films\\2026 / ')).toBe('films/2026')
    expect(cleanFolder('../../etc/./x')).toBe('etc/x')
    expect(cleanFolder(' .. ')).toBe('')
    expect(cleanFolder('.hidden/a..b')).toBe('.hidden/a..b')
  })

  it('has the folders saved to before, the latest first, each once', () => {
    const transfers = [
      { destination: 'location://media/films/', added: '2026-01-01T00:00:00Z' },
      { destination: 'location://media/music/', added: '2026-01-02T00:00:00Z' },
      { destination: 'location://media/films/', added: '2026-01-03T00:00:00Z' },
      { destination: 'location://media/', added: '2026-01-04T00:00:00Z' },
      { destination: 'location://nas/backup/', added: '2026-01-05T00:00:00Z' },
      { destination: 'location://media/.naqel-trash/20260105000000-1-0123abcd/old/', added: '2026-01-05T00:00:00Z' },
      { destination: 'file:///home/me/', added: '2026-01-06T00:00:00Z' },
    ]
    expect(recentFolders(transfers, 'media')).toEqual(['films', 'music'])
    expect(recentFolders(transfers, 'media', 1)).toEqual(['films'])
    expect(recentFolders(transfers, 'other')).toEqual([])
  })
})
