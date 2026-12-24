import { describe, expect, it } from 'vitest'
import type { JobInfo, JobSnapshot, JobState } from '../api/client'
import type { NaqelEvent } from '../api/events'
import { activity, apply, counts, direction, locationsOf, matches, needsSignIn, outcome, shows, totalSize, writeModes } from './jobs'

const snapshot = (transferred: number, total: number | null = 10, rate = 0): JobSnapshot =>
  ({ state: 'Transferring', transferred, total, rate, contentComplete: false, files: [], error: null, facts: [] }) as JobSnapshot

const job = (id: string, state: JobState = 'Queued', progress = snapshot(0)): JobInfo =>
  ({ id, reference: `https://example.test/${id}`, destination: 'location://downloads/', engine: 'naqel', resolver: 'naqel', state, progress }) as JobInfo

const changed = (kind: 'Added' | 'StateChanged' | 'Completed' | 'Failed' | 'Removed', changedJob: JobInfo): NaqelEvent => ({
  type: 'job',
  time: '',
  kind,
  job: changedJob,
})

describe('the jobs the UI shows', () => {
  it('counts them as the side bar does', () => {
    const jobs = [job('a', 'Transferring'), job('b', 'Completed'), job('c', 'Failed'), job('d', 'Seeding'), job('e', 'Paused')]

    expect(counts(jobs)).toEqual({ all: 5, active: 2, completed: 2, failed: 1 })
    expect(jobs.filter((j) => matches('active', j.state)).map((j) => j.id)).toEqual(['a', 'e'])
  })

  it('says which failed for want of an account', () => {
    const failed = (kind: string, state: JobState = 'Failed') => ({ ...job('a', state), error: { kind, message: 'Why', isTransient: false } }) as unknown as JobInfo

    expect([failed('Unauthorized'), failed('NotFound'), failed('Unauthorized', 'Queued'), job('b', 'Failed')].map(needsSignIn)).toEqual([true, false, false, false])
  })

  it('sums what moves now: how many, how fast, how far where it is known', () => {
    const jobs = [
      job('a', 'Transferring', snapshot(20, 100, 3_000)),
      job('b', 'Transferring', snapshot(60, 100, 2_000)),
      job('c', 'Preparing', snapshot(0, null)),
      job('d', 'Paused', snapshot(5, 10, 0)),
      job('e', 'Completed', snapshot(10, 10)),
    ]

    expect(activity(jobs)).toEqual({ running: 3, transferring: true, bytesPerSecond: 5_000, percent: 40 })
    expect(activity([job('x', 'Paused')])).toEqual({ running: 0, transferring: false, bytesPerSecond: 0, percent: null })
    expect(totalSize(jobs)).toBe(220)
  })

  it('follows the events: added, changed and removed jobs, and progress', () => {
    const byId = new Map([['a', job('a')]])

    apply(byId, changed('Added', job('b')))
    apply(byId, changed('StateChanged', job('a', 'Transferring')))
    apply(byId, { type: 'progress', time: '', jobs: [{ jobId: 'a', progress: snapshot(7) }, { jobId: 'gone', progress: snapshot(1) }] })

    expect([...byId.keys()]).toEqual(['a', 'b'])
    expect(byId.get('a')?.state).toBe('Transferring')
    expect(byId.get('a')?.progress.transferred).toBe(7)
    expect(byId.has('gone')).toBe(false)

    apply(byId, changed('Removed', job('a')))
    expect([...byId.keys()]).toEqual(['b'])
  })

  it('tells which events end a job, for the toasts', () => {
    expect(outcome(changed('Completed', job('a', 'Completed')))).toEqual({ job: job('a', 'Completed'), failed: false })
    expect(outcome(changed('Failed', job('a', 'Failed')))?.failed).toBe(true)
    expect(outcome(changed('StateChanged', job('a')))).toBeNull()
    expect(outcome({ type: 'locations', time: '' })).toBeNull()
  })
})

describe('the way a transfer goes', () => {
  const going = (reference: string, destination: string, resolver = 'naqel') => ({ reference, destination, resolver })

  it('is a download from a link, an upload to one, and a copy between this side\'s own places', () => {
    expect(direction(going('https://example.test/a.iso', 'location://downloads/'))).toBe('download')
    expect(direction(going('magnet:?xt=urn:btih:abc', 'file:///home/me/Downloads/'))).toBe('download')
    expect(direction(going('location://media/a.mkv', 'https://dav.example.test/films/'))).toBe('upload')
    expect(direction(going('file:///home/me/a.pdf', 'sftp://nas/backup/'))).toBe('upload')
    expect(direction(going('location://media/a.mkv', 'location://backup/'))).toBe('copy')
    expect(direction(going('file:///home/me/a.pdf', 'location://nas/'))).toBe('copy')
    // Another engine gets the content from its network, even from a torrent file in a location
    expect(direction(going('location://downloads/film.torrent', 'location://downloads/', 'bittorrent'))).toBe('download')
    // From one server to another, it leaves this side: an upload
    expect(direction(going('https://a.example.test/x', 'https://b.example.test/y/'))).toBe('upload')
  })

  it('touches the locations it reads from or saves to', () => {
    expect(locationsOf(going('location://media/a.mkv', 'location://backup/films/'))).toEqual(['media', 'backup'])
    expect(locationsOf(going('https://example.test/a', 'location://downloads/'))).toEqual(['downloads'])
    expect(locationsOf(going('https://example.test/a', 'file:///tmp/'))).toEqual([])
    expect(locationsOf(going('not a link', 'location://downloads/'))).toEqual(['downloads'])
  })

  it('decides what the list shows, with its state, way and location together', () => {
    const copy = { ...job('c', 'Completed'), reference: 'location://media/a', destination: 'location://backup/' }
    const download = job('d', 'Transferring')
    const all = { state: 'all' as const, direction: null, location: null }

    expect([copy, download].filter((each) => shows(all, each)).map((each) => each.id)).toEqual(['c', 'd'])
    expect([copy, download].filter((each) => shows({ ...all, direction: 'copy' }, each)).map((each) => each.id)).toEqual(['c'])
    expect([copy, download].filter((each) => shows({ ...all, location: 'downloads' }, each)).map((each) => each.id)).toEqual(['d'])
    expect([copy, download].filter((each) => shows({ ...all, state: 'active', location: 'media' }, each))).toEqual([])
  })
})

describe('what a transfer does with a file that is there', () => {
  it('is offered in words, keeping both first, as the setting does by default', () => {
    expect(writeModes.map((mode) => [mode.value, mode.label])).toEqual([
      ['KeepBoth', 'Keep both'],
      ['Overwrite', 'Replace'],
      ['Fail', 'Fail the transfer'],
    ])
    expect(writeModes[0]!.description).toBe('The new file gets a number in its name, such as report (1).pdf.')
  })
})
