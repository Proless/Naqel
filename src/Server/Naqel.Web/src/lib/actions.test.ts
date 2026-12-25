import { describe, expect, it } from 'vitest'
import type { JobInfo, JobState } from '../api/client'
import { arrange, canPause, canResume, parseLinks } from './actions'

const job = (id: string, name: string, transferred: number, total: number | null): JobInfo =>
  ({ id, reference: `https://example.test/${name}`, state: 'Transferring', progress: { files: [], transferred, total } }) as unknown as JobInfo

describe('what can be done with transfers', () => {
  it('pauses and resumes in the states the desktop does', () => {
    const states: JobState[] = ['Queued', 'Preparing', 'Checking', 'Transferring', 'AwaitingResponse', 'Paused', 'Finishing', 'Seeding', 'Completed', 'Failed']
    expect(states.filter(canPause)).toEqual(['Queued', 'Preparing', 'Checking', 'Transferring', 'AwaitingResponse'])
    expect(states.filter(canResume)).toEqual(['Paused', 'Failed'])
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

    expect(arrange(jobs, '', 'newest').map((j) => j.id)).toEqual(['3', '2', '1'])
    expect(arrange(jobs, '', 'oldest').map((j) => j.id)).toEqual(['1', '2', '3'])
    expect(arrange(jobs, '', 'name').map((j) => j.id)).toEqual(['2', '3', '1'])
    expect(arrange(jobs, '', 'size').map((j) => j.id)).toEqual(['2', '1', '3'])
    expect(arrange(jobs, ' B-', 'oldest').map((j) => j.id)).toEqual(['1', '3'])
    expect(jobs.map((j) => j.id)).toEqual(['1', '2', '3'])
  })

  it('takes one that completed as new by when it did, and another by when it was added', () => {
    const jobs = [
      { ...job('old', 'a.zip', 1, 1), added: '2026-01-01T00:00:00+00:00', completed: '2026-01-05T00:00:00+00:00' },
      { ...job('new', 'b.zip', 1, 1), added: '2026-01-03T00:00:00+00:00', completed: '2026-01-04T00:00:00+00:00' },
      { ...job('waiting', 'c.zip', 0, 1), added: '2026-01-02T00:00:00+00:00', completed: null },
    ]

    expect(arrange(jobs, '', 'newest').map((j) => j.id)).toEqual(['old', 'new', 'waiting'])
    expect(arrange(jobs, '', 'oldest').map((j) => j.id)).toEqual(['waiting', 'new', 'old'])
  })
})
