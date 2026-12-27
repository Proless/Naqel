import { describe, expect, it } from 'vitest'
import type { JobInfo, JobState } from '../api/client'
import { arrange, canContinue, canPause, canResume, parseLinks, search } from './actions'

const job = (id: string, name: string, transferred: number, total: number | null): JobInfo =>
  ({ id, reference: `https://example.test/${name}`, state: 'Transferring', progress: { files: [], transferred, total } }) as unknown as JobInfo

describe('what can be done with transfers', () => {
  it('pauses and resumes in the states the desktop does', () => {
    const states: JobState[] = ['Queued', 'Preparing', 'Checking', 'Transferring', 'Saving', 'AwaitingResponse', 'Paused', 'Finishing', 'Seeding', 'Completed', 'Failed']
    expect(states.filter(canPause)).toEqual(['Queued', 'Preparing', 'Checking', 'Transferring', 'Saving', 'AwaitingResponse'])
    expect(states.filter(canResume)).toEqual(['Paused', 'Failed'])
  })

  it('has one that waits to be tried again go on now, and one in the queue not', () => {
    const waiting = { ...job('1', 'a.zip', 0, 1), state: 'Queued' as const, waitsUntil: '2026-01-02T00:00:00+00:00' }
    expect([waiting, { ...waiting, waitsUntil: null }, { ...waiting, state: 'Failed' as const, waitsUntil: null }].map(canContinue)).toEqual([true, false, true])
  })

  it('has one that waits for its location be tried again now', () => {
    const error = { kind: 'Network', message: 'Not mounted' } as JobInfo['error']
    expect(canContinue({ ...job('1', 'a.zip', 0, 1), state: 'Queued', waitsUntil: null, error })).toBe(true)
  })

  it('finds the links in what was pasted, one per line or space, each once', () => {
    expect(parseLinks('https://a.test/1.iso\n  https://a.test/2.iso https://a.test/1.iso\n\nmagnet:?xt=urn:btih:abc')).toEqual({
      links: ['https://a.test/1.iso', 'https://a.test/2.iso', 'magnet:?xt=urn:btih:abc'],
      invalid: [],
    })
    expect(parseLinks('not-a-link location://inbox/a.bin')).toEqual({ links: ['location://inbox/a.bin'], invalid: ['not-a-link'] })
    expect(parseLinks('   ')).toEqual({ links: [], invalid: [] })
  })

  it('searches by name or link, and sorts as asked', () => {
    const jobs = [job('1', 'b-10.iso', 5, 10), job('2', 'a.zip', 1, 100), job('3', 'b-9.iso', 9, null)]

    expect(arrange(jobs, 'queue', 'newest').map((j) => j.id)).toEqual(['3', '2', '1'])
    expect(arrange(jobs, 'queue', 'oldest').map((j) => j.id)).toEqual(['1', '2', '3'])
    expect(arrange(jobs, 'queue', 'name').map((j) => j.id)).toEqual(['2', '3', '1'])
    expect(arrange(jobs, 'queue', 'size').map((j) => j.id)).toEqual(['2', '1', '3'])
    expect(search(jobs, ' B-').map((j) => j.id)).toEqual(['1', '3'])
    expect(search(jobs, ' ')).toHaveLength(3)
    expect(jobs.map((j) => j.id)).toEqual(['1', '2', '3'])
  })

  it('has the next to start first in the queue unless asked otherwise, and the newest in every other group', () => {
    const jobs = [job('1', 'a.zip', 0, 1), job('2', 'b.zip', 0, 1)]

    expect(arrange(jobs, 'queue', 'default').map((j) => j.id)).toEqual(['1', '2'])
    expect((['attention', 'in-progress', 'completed'] as const).map((group) => arrange(jobs, group, 'default')[0]!.id)).toEqual(['2', '2', '2'])
  })

  it('takes one that completed as new by when it did, and another by when it was added', () => {
    const jobs = [
      { ...job('old', 'a.zip', 1, 1), added: '2026-01-01T00:00:00+00:00', completed: '2026-01-05T00:00:00+00:00' },
      { ...job('new', 'b.zip', 1, 1), added: '2026-01-03T00:00:00+00:00', completed: '2026-01-04T00:00:00+00:00' },
      { ...job('waiting', 'c.zip', 0, 1), added: '2026-01-02T00:00:00+00:00', completed: null },
    ]

    expect(arrange(jobs, 'completed', 'newest').map((j) => j.id)).toEqual(['old', 'new', 'waiting'])
    expect(arrange(jobs, 'completed', 'oldest').map((j) => j.id)).toEqual(['waiting', 'new', 'old'])
  })
})
