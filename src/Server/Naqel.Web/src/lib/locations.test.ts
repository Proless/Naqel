import { describe, expect, it } from 'vitest'
import { backendText, describeSettings, locationNameError, spaceTaken, spaceText, summaryOf, type LocationInfo, type StorageKindInfo } from './locations'

describe('storage locations', () => {
  it('takes names a host may have, as the manager does, and each once', () => {
    const existing = [{ name: 'downloads' }]
    expect(locationNameError('movies', existing)).toBeNull()
    expect(locationNameError('nas-2', existing)).toBeNull()
    expect(locationNameError('a', existing)).toBeNull()
    expect(locationNameError('', existing)).toBe('Enter a name.')
    expect(locationNameError('Movies', existing)).toBe('Use lowercase letters.')
    for (const name of ['my_files', 'my.files', '-start', 'end-', 'a b', 'x'.repeat(64)]) {
      expect(locationNameError(name, existing)).toBe('Use lowercase letters, digits and hyphens, starting and ending with a letter or digit.')
    }
    expect(locationNameError('downloads', existing)).toBe('This name is already in use.')
  })

  it("shows a location's settings by their titles, and by their keys where its kind isn't known", () => {
    const kinds = [{ kind: 'folder', title: 'Folder', settings: [{ key: 'path', title: 'Folder' }] }] as StorageKindInfo[]
    const location = (kind: string) => ({ name: 'a', kind, settings: { path: '/downloads' } }) as unknown as LocationInfo
    expect(describeSettings(location('folder'), kinds)).toEqual([{ title: 'Folder', value: '/downloads' }])
    expect(describeSettings(location('s3'), kinds)).toEqual([{ title: 'path', value: '/downloads' }])
  })

  it('says how much room a location has, of how much where its storage says, and nothing where it says nothing', () => {
    expect(spaceText({ available: 12_000_000_000, total: 500_000_000_000 })).toBe('12 GB free of 500 GB')
    expect(spaceText({ available: 1_500_000 })).toBe('1.5 MB free')
    expect(spaceText({ available: 0, total: 10 })).toBe('0 B free of 10 B')
    expect(spaceText({})).toBeNull()
    expect(spaceText(undefined)).toBeNull()
  })

  it('says what disk or share it is on', () => {
    expect(backendText({ backend: '10.0.0.2:/films', backendType: 'nfs4' })).toBe('10.0.0.2:/films (nfs4)')
    expect(backendText({ backend: 'overlay', backendType: 'overlay' })).toBe('overlay')
    expect(backendText({ available: 10 })).toBeNull()
    expect(backendText(undefined)).toBeNull()
    expect(summaryOf({ available: 10, backend: '/dev/sda1', backendType: 'ext4' })?.replace(/[\u2066-\u2069]/g, '')).toBe('10 B free · /dev/sda1 (ext4)')
    expect(summaryOf({})).toBeNull()
  })

  it('says how much of it is taken, only where its storage says how big it is', () => {
    expect(spaceTaken({ available: 25, total: 100 })).toBe(75)
    expect(spaceTaken({ available: 0, total: 10 })).toBe(100)
    expect(spaceTaken({ available: 5 })).toBeNull()
    expect(spaceTaken(undefined)).toBeNull()
  })
})
