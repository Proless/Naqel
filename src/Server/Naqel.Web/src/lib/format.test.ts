import { describe, expect, it } from 'vitest'
import type { TransferInfo } from '../api/client'
import {
  amountParts,
  bytes,
  clampPercent,
  count,
  isRunning,
  transferName,
  nameParts,
  percent,
  percentParts,
  rate,
  relativeTime,
  remaining,
  stateText,
  stateTone,
  statusText,
  isHeld,
  waitsForText,
  waitsUntil,
} from './format'

// Numbers follow the user's language: 1.5 in English, 1,5 in German
const decimal = (value: number) => new Intl.NumberFormat('en', { maximumFractionDigits: 1 }).format(value)

const transfer = (reference: string, names: string[] = [], paths: string[] = names.map(() => '')) =>
  ({ reference, progress: { files: names.map((name, i) => ({ name, path: paths[i] })) } }) as unknown as TransferInfo

describe('formats', () => {
  it('writes sizes in decimal units with one decimal at most', () => {
    expect(bytes(0)).toBe('0 B')
    expect(bytes(999)).toBe('999 B')
    expect(bytes(1500)).toBe(`${decimal(1.5)} KB`)
    expect(bytes(5_000_000)).toBe('5 MB')
    expect(bytes(2_097_152)).toBe(`${decimal(2.1)} MB`)
    expect(bytes(5.8e9)).toBe(`${decimal(5.8)} GB`)
    expect(bytes(-1)).toBe('0 B')
  })

  it('writes a speed only while something moves', () => {
    expect(rate(0)).toBe('')
    expect(rate(12_400_000)).toBe(`${decimal(12.4)} MB/s`)
  })

  it('says how long is left only when it can be told', () => {
    expect(remaining(0, null, 100)).toBe('')
    expect(remaining(0, 100, 0)).toBe('')
    expect(remaining(100, 100, 10)).toBe('')
    expect(remaining(0, 10, 100)).toBe('1 s')
    expect(remaining(0, 200, 1)).toBe('3 min 20 s')
    expect(remaining(0, 2 * 3600 + 5 * 60, 1)).toBe('2 h 5 min')
  })

  it('keeps shares between 0 and 100, and has none without a whole', () => {
    expect(clampPercent(120)).toBe(100)
    expect(clampPercent(-3)).toBe(0)
    expect(clampPercent(Number.NaN)).toBe(0)
    expect(percent(5, null)).toBeNull()
    expect(percent(5, 0)).toBeNull()
    expect(percent(21, 100)).toBe(21)
    expect(percent(150, 100)).toBe(100)
  })

  it('says times relative to now', () => {
    const now = new Date('2026-12-01T12:00:00Z')
    const words = new Intl.RelativeTimeFormat('en', { numeric: 'auto' })
    expect(relativeTime(new Date('2026-12-01T11:57:00Z'), now)).toBe(words.format(-3, 'minute'))
    expect(relativeTime(new Date('2026-11-29T12:00:00Z'), now)).toBe(words.format(-2, 'day'))
  })

  it('keeps the end of a long name apart, from between two words, and a short one whole', () => {
    expect(nameParts('short.zip')).toEqual(['short.zip', ''])
    expect(nameParts('photo-library-2019-to-2026-part2.zip')).toEqual(['photo-library-2019-to', '-2026-part2.zip'])
    expect(nameParts('مكتبة الصور من عام 2019 إلى الآن')).toEqual(['مكتبة الصور من عام', ' 2019 إلى الآن'])
    expect(nameParts('x'.repeat(40))).toEqual(['x'.repeat(40), ''])
  })

  it('writes how many with their thousands apart', () => {
    expect(count(128)).toBe('128')
    expect(count(2048)).toBe('2,048')
  })

  it('splits an amount into its number and its unit, however they are written', () => {
    expect(amountParts('12.4 MB/s')).toEqual(['12.4', 'MB/s'])
    expect(amountParts('12,4 MB/s')).toEqual(['12,4', 'MB/s'])
    expect(amountParts('980 B')).toEqual(['980', 'B'])
    expect(amountParts('')).toEqual(['', ''])
  })

  it('counts a transfer as running while it is at work, not while it waits', () => {
    expect((['Queued', 'Preparing', 'Checking', 'Transferring', 'Saving', 'AwaitingResponse', 'Paused', 'Seeding', 'Completed', 'Failed'] as const).filter(isRunning)).toEqual([
      'Preparing',
      'Checking',
      'Transferring',
      'Saving',
    ])
  })

  it("names a transfer after its one file, the folder of all its files, or else its link's last part", () => {
    expect(transferName(transfer('https://www.youtube.com/playlist?list=PL1', ['a.mp4', 'b.mp4'], ['A list/a.mp4', 'A list/b.mp4']))).toBe('A list')
    expect(transferName(transfer('https://example.test/files/', ['a.bin', 'b.bin'], ['x/a.bin', 'y/b.bin']))).toBe('files')
    expect(transferName(transfer('https://example.test/files/', ['a.bin', 'b.bin'], ['a.bin', 'x/b.bin']))).toBe('files')
    expect(transferName(transfer('https://example.test/a/b.iso', ['b (1).iso']))).toBe('b (1).iso')
    expect(transferName(transfer('https://example.test/files/my%20file.zip'))).toBe('my file.zip')
    expect(transferName(transfer('location://downloads/movies/'))).toBe('movies')
    expect(transferName(transfer('https://example.test/'))).toBe('example.test')
    // A torrent's name is in its magnet link, if anywhere, until its engine learns it; the link itself never shows
    const magnet = 'magnet:?xt=urn:btih:94a19d0004b32fdc&dn=An+album%3A+live&tr=udp%3A%2F%2Ftracker.test'
    expect(transferName(transfer(magnet))).toBe('An album: live')
    expect(transferName(transfer('magnet:?xt=urn:btih:94a19d0004b32fdc&tr=udp%3A%2F%2Ftracker.test'))).toBe('Magnet link (94A19D00)')
    expect(transferName(transfer('magnet:?tr=udp%3A%2F%2Ftracker.test'))).toBe('Magnet link')
    const learned = transfer(magnet, ['1.flac', '2.flac'], ['disc/1.flac', 'disc/2.flac'])
    expect(transferName({ ...learned, progress: { ...learned.progress, title: 'The album' } })).toBe('The album')
    // One added from a list is called what the list calls it, until its file says
    expect(transferName({ ...transfer('https://www.youtube.com/watch?v=1'), title: 'Me at the zoo' })).toBe('Me at the zoo')
    expect(transferName({ ...transfer('https://www.youtube.com/watch?v=1', ['Me at the zoo.webm']), title: 'Me at the zoo' })).toBe('Me at the zoo.webm')
  })

  it('says and colours states by what they mean', () => {
    expect(stateText('AwaitingResponse')).toBe('Response required')
    expect(stateTone('Transferring')).toBe('accent')
    expect(stateTone('Seeding')).toBe('success')
    expect(stateTone('Failed')).toBe('danger')
    expect(stateTone('AwaitingResponse')).toBe('warning')
    expect(stateTone('Queued')).toBe('neutral')
    expect(stateTone('Paused')).toBe('neutral')
  })

  it('says that a queued transfer asked to come back later waits, and until when', () => {
    expect(statusText({ state: 'Queued', waitsUntil: null, error: null })).toBe('Queued')
    expect(waitsUntil({ waitsUntil: null })).toBeNull()
    expect(statusText({ state: 'Queued', waitsUntil: '2026-01-02T03:04:05+00:00', error: null })).toBe('Waiting')
    expect(waitsUntil({ waitsUntil: '2026-01-02T03:04:05+00:00' })).toEqual(new Date(Date.UTC(2026, 0, 2, 3, 4, 5)))
  })

  it('says that a queued transfer waits for its location, which has an error but no time', () => {
    const error = { kind: 'Network' as const, message: "nas:/films isn't mounted", isTransient: true, key: null } as unknown as TransferInfo['error']
    const held = { state: 'Queued' as const, waitsUntil: null, error }
    expect([statusText(held), isHeld(held)]).toEqual(['Waiting', true])
    expect(isHeld({ ...held, state: 'Failed' })).toBe(false)
    expect(isHeld({ ...held, waitsUntil: '2026-01-02T03:04:05+00:00' })).toBe(false)
  })

  it('names what a queued transfer waits for: its location or a file by its name, room, or the work folder', () => {
    const waitsFor = (key: string, args: Record<string, string>) => waitsForText({ error: { key, arguments: args } as unknown as TransferInfo['error'] })
    expect(waitsFor('naqel.locations.missing', { name: 'Films', backend: 'nas:/films' })).toBe('Waiting for Films')
    expect(waitsFor('naqel.disk.full', { needed: '5', available: '1' })).toBe('Waiting for disk space')
    expect(waitsFor('naqel.workFolder.full', { needed: '5', available: '1' })).toBe('Waiting for disk space')
    expect(waitsFor('naqel.deviceFiles.absent', {})).toBe('Waiting for your device')
    expect(waitsFor('naqel.workFolder.missing', { path: '/work', backend: 'nas:/work' })).toBe('Waiting for the work folder')
  })

  it('splits a share into its number and its percent sign, in the language\'s order', () => {
    expect(percentParts(75.9)).toEqual([
      { text: '75', sign: false },
      { text: '%', sign: true },
    ])
  })
})
