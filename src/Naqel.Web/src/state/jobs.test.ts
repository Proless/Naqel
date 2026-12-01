import { describe, expect, it } from 'vitest'
import type { JobInfo, JobSnapshot, JobState } from '../api/client'
import type { NaqelEvent } from '../api/events'
import { createJobs } from './jobs'

const snapshot = (transferred: number): JobSnapshot =>
  ({ state: 'Transferring', transferred, total: 10, rate: 0, contentComplete: false, files: [], error: null }) as JobSnapshot

const job = (id: string, state: JobState = 'Queued'): JobInfo =>
  ({ id, reference: `https://example.test/${id}`, destination: 'location://downloads/', state, progress: snapshot(0) }) as JobInfo

const changed = (kind: 'Added' | 'StateChanged' | 'Removed', changedJob: JobInfo): NaqelEvent => ({
  type: 'job',
  time: '',
  kind,
  job: changedJob,
})

describe('the jobs the UI shows', () => {
  it('lists them in the order they came, and counts them as the side bar does', () => {
    const jobs = createJobs()
    jobs.reset([job('a', 'Transferring'), job('b', 'Completed'), job('c', 'Failed'), job('d', 'Seeding'), job('e', 'Paused')])

    expect(jobs.all.value.map((j) => j.id)).toEqual(['a', 'b', 'c', 'd', 'e'])
    expect(jobs.counts.value).toEqual({ all: 5, active: 2, completed: 2, failed: 1 })
    expect(jobs.filtered('active').map((j) => j.id)).toEqual(['a', 'e'])
    expect(jobs.filtered('completed').map((j) => j.id)).toEqual(['b', 'd'])
  })

  it('follows the events: added, changed and removed jobs, and progress', () => {
    const jobs = createJobs()
    jobs.reset([job('a')])

    jobs.apply(changed('Added', job('b')))
    jobs.apply(changed('StateChanged', job('a', 'Transferring')))
    jobs.apply({ type: 'progress', time: '', jobs: [{ jobId: 'a', progress: snapshot(7) }, { jobId: 'gone', progress: snapshot(1) }] })

    expect(jobs.all.value.map((j) => j.id)).toEqual(['a', 'b'])
    expect(jobs.get('a')?.state).toBe('Transferring')
    expect(jobs.get('a')?.progress.transferred).toBe(7)
    expect(jobs.get('gone')).toBeUndefined()

    jobs.apply(changed('Removed', job('a')))
    jobs.apply({ type: 'locations', time: '' })

    expect(jobs.all.value.map((j) => j.id)).toEqual(['b'])
    expect(jobs.counts.value.active).toBe(1)
  })

  it('starts over when listed again, as after the connection was lost', () => {
    const jobs = createJobs()
    jobs.reset([job('a'), job('b')])

    jobs.reset([job('b', 'Completed')])

    expect(jobs.all.value.map((j) => j.id)).toEqual(['b'])
    expect(jobs.counts.value).toEqual({ all: 1, active: 0, completed: 1, failed: 0 })
  })
})
