import { describe, expect, it } from 'vitest'
import { announcementOf, deviceIdOf, entriesDropped, entriesOf, isOfDevice, placeholderOf, sameFiles, type DeviceFiles } from './device-files'

const file = (name: string, content = name, lastModified = 1000) => new File([content], name, { lastModified })
const at = (path: string, content?: string) => ({ path, file: file(path.split('/').pop()!, content) })

describe('files of this device', () => {
  it('are an entry each, or their folder one', () => {
    const entries = entriesOf([at('a.txt', '12345'), at('Trip/1/b.jpg', '123'), at('c.txt'), at('Trip/d.jpg', '12')])
    expect(entries.map(({ name, isFolder, size, files }) => [name, isFolder, size, files.map(({ path }) => path)])).toEqual([
      ['a.txt', false, 5, ['a.txt']],
      ['Trip', true, 5, ['Trip/1/b.jpg', 'Trip/d.jpg']],
      ['c.txt', false, 5, ['c.txt']],
    ])
  })

  it('come with all that is in the folders dropped, however many times the browser is asked', async () => {
    const entryOf = (path: string) => ({ isDirectory: false, fullPath: `/${path}`, file: (done: (file: File) => void) => done(file(path.split('/').pop()!)) })
    const folder = (batches: unknown[][]) => ({ isDirectory: true, createReader: () => ({ readEntries: (done: (some: unknown[]) => void) => done(batches.shift() ?? []) }) })
    const trip = folder([[entryOf('Trip/a.jpg')], [folder([[entryOf('Trip/1/b.jpg')]]), entryOf('Trip/c.jpg')]])
    const item = (entry: unknown, itsFile: File | null) => ({ kind: 'file', webkitGetAsEntry: () => entry, getAsFile: () => itsFile })
    const dropped = { items: [item(trip, null), item(null, file('x.txt')), { kind: 'string' }, item(folder([]), null)] } as unknown as DataTransfer

    const entries = await entriesDropped(dropped)
    expect(entries.map(({ name, files }) => [name, files.map(({ path }) => path)])).toEqual([
      ['Trip', ['Trip/a.jpg', 'Trip/1/b.jpg', 'Trip/c.jpg']],
      ['x.txt', ['x.txt']],
    ])
  })

  it('are the same when chosen again only by path, size and date', () => {
    const [entry] = entriesOf([at('Trip/a.jpg', '123'), at('Trip/b.jpg', '45')])
    const announced = { files: announcementOf(entry!).reverse() } as unknown as DeviceFiles
    expect(sameFiles(announced, entry)?.map(({ name }) => name)).toEqual(['b.jpg', 'a.jpg'])

    expect(sameFiles(announced, entriesOf([at('Trip/a.jpg', '123')])[0])).toBeNull()
    expect(sameFiles(announced, entriesOf([at('Trip/a.jpg', '123'), at('Trip/b.jpg', '456')])[0])).toBeNull()
    expect(sameFiles(announced, entriesOf([at('Trip/a.jpg', '123'), { path: 'Trip/b.jpg', file: file('b.jpg', '45', 2000) }])[0])).toBeNull()
    expect(sameFiles(announced, undefined)).toBeNull()
  })

  it('are told from what is in a location, before they are added and after', () => {
    const [entry] = entriesOf([at('100% new.txt')])
    expect(isOfDevice(placeholderOf(entry!))).toBe(true)
    expect(deviceIdOf(placeholderOf(entry!))).toBeNull()
    expect(deviceIdOf('location://device-0123456789ab/a.txt')).toBe('0123456789ab')
    expect(isOfDevice('location://device-backup/a.txt')).toBe(false)
    expect(isOfDevice('https://example.test/location://device-0123456789ab/a.txt')).toBe(false)
  })
})
