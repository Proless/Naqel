import { describe, expect, it } from 'vitest'
import type { TransferInfo, TransferSnapshot, TransferStatus } from '../api/client'
import type { NaqelEvent } from '../api/events'
import { activity, apply, labelsOf, locationsOf, matches, placeText, remainingSize, signInLink, siteOf, typeOf, typeToBe, writeModes } from './transfers'

const snapshot = (transferred: number, total: number | null = 10, rate = 0): TransferSnapshot =>
  ({ title: null, state: 'Transferring', transferred, total, rate, saved: null, checked: null, contentComplete: false, files: [], error: null, facts: [] }) as TransferSnapshot

const transfer = (id: string, state: TransferStatus = 'Queued', progress = snapshot(0)): TransferInfo =>
  ({ id, source: `https://example.test/${id}`, destination: 'location://downloads/', engine: 'naqel', resolver: 'naqel', type: 'Download', state, progress }) as TransferInfo

const changed = (kind: 'Added' | 'StateChanged' | 'Completed' | 'Failed' | 'Removed', changedTransfer: TransferInfo): NaqelEvent => ({
  type: 'transfer',
  time: '',
  kind,
  transfer: changedTransfer,
})

describe('the transfers the UI shows', () => {
  it('says which link failed for want of an account', () => {
    const failed = (kind: string, side = 'Source', state: TransferStatus = 'Failed') => ({ ...transfer('a', state), error: { kind, side, message: 'Why', isTransient: false } }) as unknown as TransferInfo

    expect([failed('Unauthorized'), failed('Unauthorized', 'Target'), failed('NotFound'), failed('Unauthorized', 'Source', 'Queued'), transfer('b', 'Failed')].map(signInLink)).toEqual([
      'https://example.test/a',
      'location://downloads/',
      null,
      null,
      null,
    ])
  })

  it('sums what moves now: how many, how fast, how far where it is known', () => {
    const transfers = [
      transfer('a', 'Transferring', snapshot(20, 100, 3_000)),
      transfer('b', 'Transferring', snapshot(60, 100, 2_000)),
      transfer('c', 'Preparing', snapshot(0, null)),
      transfer('d', 'Paused', snapshot(5, 10, 0)),
      transfer('e', 'Completed', snapshot(10, 10)),
    ]

    expect(activity(transfers)).toEqual({ running: 3, transferring: true, bytesPerSecond: 5_000, percent: 40 })
    expect(activity([transfer('x', 'Paused')])).toEqual({ running: 0, transferring: false, bytesPerSecond: 0, percent: null })
    expect(remainingSize(transfers)).toBe(80 + 40 + 5)
  })

  it('counts how much was compared while a saved file is checked, where its engine says', () => {
    expect(activity([transfer('a', 'Checking', { ...snapshot(100, 100), checked: 25 })]).percent).toBe(25)
    expect(activity([transfer('a', 'Checking', { ...snapshot(100, 100), checked: null })]).percent).toBe(100)
    expect(activity([transfer('a', 'Transferring', { ...snapshot(50, 100), checked: null })]).percent).toBe(50)
  })

  it('counts how much was saved once an engine has made all of it, and how fast', () => {
    const saving = activity([transfer('a', 'Saving', { ...snapshot(100, 100, 5), saved: 40 })])
    expect([saving.percent, saving.transferring, saving.bytesPerSecond]).toEqual([40, true, 5])
  })

  it('follows the events: added, changed and removed transfers, and progress', () => {
    const byId = new Map([['a', transfer('a')]])

    apply(byId, changed('Added', transfer('b')))
    apply(byId, changed('StateChanged', transfer('a', 'Transferring')))
    apply(byId, { type: 'progress', time: '', transfers: [{ transferId: 'a', progress: snapshot(7) }, { transferId: 'gone', progress: snapshot(1) }] })

    expect([...byId.keys()]).toEqual(['a', 'b'])
    expect(byId.get('a')?.state).toBe('Transferring')
    expect(byId.get('a')?.progress.transferred).toBe(7)
    expect(byId.has('gone')).toBe(false)

    apply(byId, changed('Removed', transfer('a')))
    expect([...byId.keys()]).toEqual(['b'])
  })
})

describe('what type a transfer is, and where from and to', () => {
  const going = (source: string, destination: string, resolver = 'naqel', move = false) => ({ source, destination, resolver, move, type: 'Download' as const })

  it('is a download from a link, an upload to one, and a copy or a move between two places alike', () => {
    expect(typeToBe(going('https://example.test/a.iso', 'location://downloads/'))).toBe('download')
    expect(typeToBe(going('magnet:?xt=urn:btih:abc', 'file:///home/me/Downloads/'))).toBe('download')
    expect(typeToBe(going('location://media/a.mkv', 'https://dav.example.test/films/'))).toBe('upload')
    expect(typeToBe(going('file:///home/me/a.pdf', 'sftp://nas/backup/'))).toBe('upload')
    expect(typeToBe(going('location://media/a.mkv', 'location://backup/'))).toBe('copy')
    expect(typeToBe(going('file:///home/me/a.pdf', 'location://nas/'))).toBe('copy')
    expect(typeToBe(going('location://media/a.mkv', 'location://backup/', 'naqel', true))).toBe('move')
    // Another engine gets the content from its network, even from a torrent file in a location
    expect(typeToBe(going('location://downloads/film.torrent', 'location://downloads/', 'bittorrent'))).toBe('download')
    // The user's device is neither
    expect(typeToBe(going('location://device-0123456789ab/a.mkv', 'location://backup/'))).toBe('upload')
    expect(typeToBe(going('device:/Trip/#9000000-3-0', 'location://backup/'))).toBe('upload')
    expect(typeToBe(going('location://device-0123456789ab/a.torrent', 'location://backup/', 'bittorrent'))).toBe('download')
    expect(typeToBe(going('https://a.example.test/x', 'https://b.example.test/y/'))).toBe('copy')
  })

  it('is as the server says, once added', () => {
    expect(typeOf({ type: 'Copy' })).toBe('copy')
  })

  it('touches the locations it reads from or saves to', () => {
    expect(locationsOf(going('location://media/a.mkv', 'location://backup/films/'))).toEqual(['media', 'backup'])
    expect(locationsOf(going('https://example.test/a', 'location://downloads/'))).toEqual(['downloads'])
    expect(locationsOf(going('location://device-0123456789ab/a.mkv', 'location://backup/'))).toEqual(['backup'])
    expect(placeText('location://device-0123456789ab/Trip/')).toBe('Your device')
    expect(locationsOf(going('https://example.test/a', 'file:///tmp/'))).toEqual([])
    expect(locationsOf(going('not a link', 'location://downloads/'))).toEqual(['downloads'])
  })

  it('names a place in a few words: a site, a location with the folder in it, or a folder of the computer', () => {
    expect(placeText('https://releases.ubuntu.com/24.04/ubuntu.iso')).toBe('releases.ubuntu.com')
    expect(placeText('https://dav.example.test:8443/films/')).toBe('dav.example.test:8443')
    expect(placeText('location://nas/')).toBe('nas')
    expect(placeText('location://nas/a.bin')).toBe('nas')
    expect(placeText('location://nas/Backups/2026/')).toBe('nas / Backups/2026')
    expect(placeText('location://nas/My%20files/a.bin')).toBe('nas / My files')
    expect(placeText('file:///home/me/Downloads/')).toBe('/home/me/Downloads')
    expect(placeText('file:///C:/Users/me/a.pdf')).toBe('C:/Users/me')
    // None of these names a place
    expect(placeText('magnet:?xt=urn:btih:abc')).toBe('')
    expect(placeText('location://from-your-device/1/film.torrent')).toBe('')
    expect(placeText('not a link')).toBe('')
  })

  it("is with the site it comes from, an upload with the one it goes to, a location's folder left out", () => {
    expect(siteOf(going('https://files.example.test/a.zip', 'location://downloads/'))).toBe('files.example.test')
    expect(siteOf({ ...going('location://nas/a.zip', 'https://dav.example.test/films/'), type: 'Upload' })).toBe('dav.example.test')
    expect(siteOf(going('location://nas/Backups/a.zip', 'location://offsite/'))).toBe('nas')
  })

  it('decides what the list shows, with its type and location together', () => {
    const copy = { ...transfer('c', 'Completed'), type: 'Copy' as const, source: 'location://media/a', destination: 'location://backup/', labels: ['work', 'any'] }
    const download = { ...transfer('d', 'Transferring'), labels: ['work', 'Films'] }
    const all = { type: null, location: null, label: null }
    const shown = (filter: Parameters<typeof matches>[0]) => [copy, download].filter((each) => matches(filter, each)).map((each) => each.id)

    expect(shown(all)).toEqual(['c', 'd'])
    expect(shown({ ...all, type: 'copy' })).toEqual(['c'])
    expect(shown({ ...all, location: 'downloads' })).toEqual(['d'])
    expect(shown({ ...all, type: 'download', location: 'media' })).toEqual([])
    expect(shown({ ...all, label: 'work' })).toEqual(['c', 'd'])
    expect(shown({ ...all, label: 'Films' })).toEqual(['d'])
    expect(shown({ ...all, type: 'copy', label: 'Films' })).toEqual([])
    expect(labelsOf([copy, download])).toEqual(['any', 'Films', 'work'])
  })
})

describe('what a transfer does with a file that is there', () => {
  it('is offered in words, keeping both first, as the setting does by default', () => {
    expect(writeModes.map((mode) => [mode.value, mode.label])).toEqual([
      ['KeepBoth', 'Keep both'],
      ['Overwrite', 'Replace'],
      ['Skip', 'Skip'],
      ['SkipUnchanged', 'Skip unchanged files'],
      ['Fail', 'Fail the transfer'],
    ])
    expect(writeModes[0]!.description).toBe('The new file gets a number in its name, such as report (1).pdf.')
  })
})
