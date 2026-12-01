import { describe, expect, it } from 'vitest'
import type { JobInfo, JobSnapshot, JobState } from '../api/client'
import type { NaqelEvent } from '../api/events'
import { activity, apply, counts, matches, outcome, totalSize } from './jobs'

const snapshot = (transferred: number, total: number | null = 10, rate = 0): JobSnapshot =>
  ({ state: 'Transferring', transferred, total, rate, contentComplete: false, files: [], error: null }) as JobSnapshot

const job = (id: string, state: JobState = 'Queued', progress = snapshot(0)): JobInfo =>
  ({ id, reference: `https://example.test/${id}`, destination: 'location://downloads/', state, progress }) as JobInfo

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
