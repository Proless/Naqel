import { describe, expect, it } from 'vitest'
import { backendText, describeSettings, locationTitle, locationTitleError, missingText, setLocationTitles, shortNameError, shortNameFor, spaceTaken, spaceText, summaryOf, type LocationInfo, type StorageKindInfo } from './locations'

describe('storage locations', () => {
  it('are called anything no other is', () => {
    const others = [{ title: 'Downloads' }]
    expect(locationTitleError('Films on the NAS', others)).toBeNull()
    expect(locationTitleError('أفلام', others)).toBeNull()
    expect(locationTitleError('  ', others)).toBe('Enter a name.')
    expect(locationTitleError(' downloads', others)).toBe('This name is already in use.')
  })

  it('get a short name from what they are called, as the server makes it', () => {
    expect(shortNameFor('Films on the NAS', [])).toBe('films-on-the-nas')
    expect(shortNameFor('Ärger & Co.', [])).toBe('arger-co')
    expect(shortNameFor('أفلام', [])).toBe('location')
    expect(shortNameFor('Films', ['films', 'films-2'])).toBe('films-3')
    expect(shortNameFor(`${'a'.repeat(57)} b`, [])).toBe('a'.repeat(57))
  })

  it('take a short name that fits a link and no other has', () => {
    expect(['nas', 'a', 'films-2', 'a'.repeat(63)].map((name) => shortNameError(name, []))).toEqual([null, null, null, null])
    for (const name of ['', 'NAS', 'my films', '-a', 'a-', 'a.b', 'a'.repeat(64)]) expect(shortNameError(name, [])).toBe('Use lowercase letters, digits and hyphens.')
    expect(shortNameError('nas', ['nas'])).toBe('This short name is already in use.')
  })

  it('say what they lack where their share is missing', () => {
    expect(missingText({ available: 1 })).toBeNull()
    expect(missingText({ missing: 'nas:/films' })?.badge).toBe('Not mounted')
    expect(missingText({ missing: 'nas:/films', silent: true })?.badge).toBe('Not responding')
  })

  it('are shown as they are called, one that is not listed by its name in links', () => {
    setLocationTitles([{ name: 'nas', title: 'Films on the NAS' }])
    expect(locationTitle('nas')).toBe('Films on the NAS')
    expect(locationTitle('gone')).toBe('gone')
    setLocationTitles([])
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
