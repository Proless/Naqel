import { describe, expect, it } from 'vitest'
import type { JobInfo, JobState } from '../api/client'
import { attentionIcon, attentionItems, byGroup, groupOf } from './groups'

const job = (id: string, state: JobState, extra: object = {}) =>
  ({ id, state, reference: `https://files.example.test/${id}.zip`, destination: 'location://downloads/', resolver: 'naqel', error: null, ...extra }) as unknown as JobInfo
const failed = (id: string, kind = 'NotFound', message = 'It is not there (404)', extra: object = {}) =>
  job(id, 'Failed', { error: { kind, message, key: null, arguments: {}, isTransient: false }, ...extra })
const ids = (jobs: readonly JobInfo[]) => attentionItems(jobs).map((item) => item.jobs.map((each) => each.id).join('+'))

describe('the groups of the transfers', () => {
  it('have each state in one, by what it needs', () => {
    const states: Record<JobState, string> = {
      AwaitingResponse: 'attention',
      Failed: 'attention',
      Preparing: 'in-progress',
      Checking: 'in-progress',
      Transferring: 'in-progress',
      Saving: 'in-progress',
      Finishing: 'in-progress',
      Queued: 'queue',
      Paused: 'queue',
      Completed: 'completed',
      Seeding: 'completed',
    }
    expect(Object.keys(states).map((state) => [state, groupOf(job('one', state as JobState))])).toEqual(Object.entries(states))
  })

  it('have one that waits for the user\'s device with those that need the user, and one that waits for a location in the queue', () => {
    const waits = (key: string) => groupOf(job('one', 'Queued', { error: { kind: 'Network', message: '', key, arguments: {}, isTransient: true } }))
    expect(waits('naqel.deviceFiles.absent')).toBe('attention')
    expect(waits('naqel.location.missing')).toBe('queue')
  })

  it('have the transfers of every type, in the order they came', () => {
    const jobs = [
      job('download', 'Transferring'),
      job('queued', 'Queued'),
      job('upload', 'Transferring', { reference: 'location://nas/a', destination: 'https://dav.example.test/' }),
      job('copy', 'Preparing', { reference: 'location://nas/a', destination: 'location://offsite/' }),
      job('done', 'Seeding'),
    ]
    const grouped = byGroup(jobs)

    expect(grouped['in-progress'].map((each) => each.id)).toEqual(['download', 'upload', 'copy'])
    expect(grouped.queue.map((each) => each.id)).toEqual(['queued'])
    expect(grouped.completed.map((each) => each.id)).toEqual(['done'])
    expect(grouped.attention).toEqual([])
  })
})

describe('the rows of what needs attention', () => {
  it('have those that failed alike together, three or more, where the first of them was', () => {
    expect(ids([job('asks', 'AwaitingResponse'), failed('a'), failed('other', 'Network', 'No route'), failed('b'), failed('c')])).toEqual(['asks', 'a+b+c', 'other'])
    // Two say more by their names
    expect(ids([failed('a'), failed('b')])).toEqual(['a', 'b'])
  })

  it('go by the kind of failure, as its words may name the file, or by the words where the kind is not known', () => {
    expect(ids([failed('a', 'NotFound', 'a.zip is not there'), failed('b', 'NotFound', 'b.zip is not there'), failed('c', 'NotFound', 'c.zip is not there')])).toEqual(['a+b+c'])
    expect(ids([failed('a', 'Unknown', 'This'), failed('b', 'Unknown', 'That'), failed('c', 'Unknown', 'Those')])).toEqual(['a', 'b', 'c'])
    expect(ids([failed('a', 'Unknown', 'This'), failed('b', 'Unknown', 'This'), failed('c', 'Unknown', 'This')])).toEqual(['a+b+c'])
  })

  it('go by the site, an upload by the one it goes to', () => {
    const elsewhere = { reference: 'https://other.example.test/x.zip' }
    const up = (id: string, to: string) => failed(id, 'NotFound', 'Gone', { reference: `location://nas/${id}`, destination: to })

    expect(ids([failed('a'), failed('b'), failed('c', 'NotFound', 'It is not there (404)', elsewhere)])).toEqual(['a', 'b', 'c'])
    expect(ids([up('a', 'https://dav.example.test/1/'), up('b', 'https://dav.example.test/2/'), up('c', 'https://dav.example.test/3/')])).toEqual(['a+b+c'])
  })

  it('never have those waiting for a response together, as each asks for its own', () => {
    expect(ids([job('a', 'AwaitingResponse'), job('b', 'AwaitingResponse'), job('c', 'AwaitingResponse')])).toEqual(['a', 'b', 'c'])
  })

  it('show why by an icon', () => {
    expect(attentionIcon(job('a', 'AwaitingResponse'))).toBe('i-lucide-message-circle-question')
    expect(attentionIcon(failed('a', 'Unauthorized'))).toBe('i-lucide-key-round')
    expect(attentionIcon(failed('a'))).toBe('i-lucide-circle-alert')
  })
})
