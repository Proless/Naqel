import { describe, expect, it } from 'vitest'
import type { TransferInfo, TransferStatus } from '../api/client'
import { attentionIcon, attentionItems, byGroup, groupOf } from './groups'

const transfer = (id: string, state: TransferStatus, extra: object = {}) =>
  ({ id, state, source: `https://files.example.test/${id}.zip`, destination: 'location://downloads/', resolver: 'naqel', type: 'Download', error: null, ...extra }) as unknown as TransferInfo
const failed = (id: string, kind = 'NotFound', message = 'It is not there (404)', extra: object = {}) =>
  transfer(id, 'Failed', { error: { kind, message, key: null, arguments: {}, isTransient: false }, ...extra })
const ids = (transfers: readonly TransferInfo[]) => attentionItems(transfers).map((item) => item.transfers.map((each) => each.id).join('+'))

describe('the groups of the transfers', () => {
  it('have each state in one, by what it needs', () => {
    const states: Record<TransferStatus, string> = {
      AwaitingResponse: 'attention',
      Failed: 'attention',
      Preparing: 'in-progress',
      Checking: 'in-progress',
      Transferring: 'in-progress',
      Saving: 'in-progress',
      Queued: 'queue',
      Paused: 'queue',
      Completed: 'completed',
      Seeding: 'completed',
    }
    expect(Object.keys(states).map((state) => [state, groupOf(transfer('one', state as TransferStatus))])).toEqual(Object.entries(states))
  })

  it('have one that waits for the user\'s device with those that need the user, and one that waits for a location in the queue', () => {
    const waits = (key: string) => groupOf(transfer('one', 'Queued', { error: { kind: 'Network', message: '', key, arguments: {}, isTransient: true } }))
    expect(waits('naqel.deviceFiles.absent')).toBe('attention')
    expect(waits('naqel.location.missing')).toBe('queue')
  })

  it('have the transfers of every type, in the order they came', () => {
    const transfers = [
      transfer('download', 'Transferring'),
      transfer('queued', 'Queued'),
      transfer('upload', 'Transferring', { source: 'location://nas/a', destination: 'https://dav.example.test/' }),
      transfer('copy', 'Preparing', { source: 'location://nas/a', destination: 'location://offsite/' }),
      transfer('done', 'Seeding'),
    ]
    const grouped = byGroup(transfers)

    expect(grouped['in-progress'].map((each) => each.id)).toEqual(['download', 'upload', 'copy'])
    expect(grouped.queue.map((each) => each.id)).toEqual(['queued'])
    expect(grouped.completed.map((each) => each.id)).toEqual(['done'])
    expect(grouped.attention).toEqual([])
  })
})

describe('the rows of what needs attention', () => {
  it('have those that failed alike together, three or more, where the first of them was', () => {
    expect(ids([transfer('asks', 'AwaitingResponse'), failed('a'), failed('other', 'Network', 'No route'), failed('b'), failed('c')])).toEqual(['asks', 'a+b+c', 'other'])
    // Two say more by their names
    expect(ids([failed('a'), failed('b')])).toEqual(['a', 'b'])
  })

  it('go by the kind of failure, as its words may name the file, or by the words where the kind is not known', () => {
    expect(ids([failed('a', 'NotFound', 'a.zip is not there'), failed('b', 'NotFound', 'b.zip is not there'), failed('c', 'NotFound', 'c.zip is not there')])).toEqual(['a+b+c'])
    expect(ids([failed('a', 'Unknown', 'This'), failed('b', 'Unknown', 'That'), failed('c', 'Unknown', 'Those')])).toEqual(['a', 'b', 'c'])
    expect(ids([failed('a', 'Unknown', 'This'), failed('b', 'Unknown', 'This'), failed('c', 'Unknown', 'This')])).toEqual(['a+b+c'])
  })

  it('go by the site, an upload by the one it goes to', () => {
    const elsewhere = { source: 'https://other.example.test/x.zip' }
    const up = (id: string, to: string) => failed(id, 'NotFound', 'Gone', { type: 'Upload', source: `location://nas/${id}`, destination: to })

    expect(ids([failed('a'), failed('b'), failed('c', 'NotFound', 'It is not there (404)', elsewhere)])).toEqual(['a', 'b', 'c'])
    expect(ids([up('a', 'https://dav.example.test/1/'), up('b', 'https://dav.example.test/2/'), up('c', 'https://dav.example.test/3/')])).toEqual(['a+b+c'])
  })

  it('never have those waiting for a response together, as each asks for its own', () => {
    expect(ids([transfer('a', 'AwaitingResponse'), transfer('b', 'AwaitingResponse'), transfer('c', 'AwaitingResponse')])).toEqual(['a', 'b', 'c'])
  })

  it('show why by an icon', () => {
    expect(attentionIcon(transfer('a', 'AwaitingResponse'))).toBe('i-lucide-message-circle-question')
    expect(attentionIcon(failed('a', 'Unauthorized'))).toBe('i-lucide-key-round')
    expect(attentionIcon(failed('a'))).toBe('i-lucide-circle-alert')
  })
})
