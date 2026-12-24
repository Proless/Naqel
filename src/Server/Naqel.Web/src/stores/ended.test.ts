import { createPinia, setActivePinia } from 'pinia'
import { beforeEach, describe, expect, it } from 'vitest'
import type { JobInfo, JobState } from '../api/client'
import type { JobEventKind, NaqelEvent } from '../api/events'
import { useEnded } from './ended'

const job = (id: string, state: JobState) => ({ id, state }) as JobInfo
const event = (kind: JobEventKind, id: string, state: JobState): NaqelEvent => ({ type: 'job', time: '', kind, job: job(id, state) })
const ids = (jobs: JobInfo[]) => jobs.map(({ id }) => id)

describe('the transfers that ended, for the notices', () => {
  beforeEach(() => setActivePinia(createPinia()))

  it('are those that failed and those that completed, each once', () => {
    const ended = useEnded()
    ended.take(event('Added', 'a', 'Queued'))
    ended.take(event('Failed', 'a', 'Failed'))
    ended.take(event('StateChanged', 'a', 'Failed'))
    ended.take(event('Failed', 'b', 'Failed'))
    ended.take(event('Completed', 'c', 'Completed'))
    ended.take(event('Failed', 'a', 'Failed'))
    ended.take({ type: 'locations', time: '' })

    expect(ids(ended.failed)).toEqual(['b', 'a'])
    expect(ids(ended.completed)).toEqual(['c'])
  })

  it('no longer have those that are tried again or removed among the failed', () => {
    const ended = useEnded()
    for (const id of ['a', 'b', 'c']) ended.take(event('Failed', id, 'Failed'))

    ended.take(event('StateChanged', 'a', 'Queued'))
    ended.take(event('Removed', 'b', 'Failed'))

    expect(ids(ended.failed)).toEqual(['c'])
  })

  it('keep, of the failed, those that still are when the transfers are listed anew', () => {
    const ended = useEnded()
    for (const id of ['a', 'b', 'c']) ended.take(event('Failed', id, 'Failed'))

    ended.reset([job('a', 'Transferring'), job('b', 'Failed')])

    expect(ids(ended.failed)).toEqual(['b'])
  })

  it('are none once the user has heard about them, of one kind or of both', () => {
    const ended = useEnded()
    ended.take(event('Failed', 'a', 'Failed'))
    ended.take(event('Completed', 'b', 'Completed'))

    ended.heard('completed')
    expect([ids(ended.failed), ids(ended.completed)]).toEqual([['a'], []])

    ended.heard()
    expect(ended.failed).toEqual([])
  })
})
