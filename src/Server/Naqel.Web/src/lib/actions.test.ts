import { describe, expect, it } from 'vitest'
import type { TransferInfo, TransferStatus } from '../api/client'
import { arrange, canContinue, canPause, canResume, parseLinks, search } from './actions'

const transfer = (id: string, name: string, transferred: number, total: number | null): TransferInfo =>
  ({ id, reference: `https://example.test/${name}`, state: 'Transferring', progress: { files: [], transferred, total } }) as unknown as TransferInfo

describe('what can be done with transfers', () => {
  it('pauses and resumes in the states the desktop does', () => {
    const states: TransferStatus[] = ['Queued', 'Preparing', 'Checking', 'Transferring', 'Saving', 'AwaitingResponse', 'Paused', 'Seeding', 'Completed', 'Failed']
    expect(states.filter(canPause)).toEqual(['Queued', 'Preparing', 'Checking', 'Transferring', 'Saving', 'AwaitingResponse'])
    expect(states.filter(canResume)).toEqual(['Paused', 'Failed'])
  })

  it('has one that waits to be tried again go on now, and one in the queue not', () => {
    const waiting = { ...transfer('1', 'a.zip', 0, 1), state: 'Queued' as const, waitsUntil: '2026-01-02T00:00:00+00:00' }
    expect([waiting, { ...waiting, waitsUntil: null }, { ...waiting, state: 'Failed' as const, waitsUntil: null }].map(canContinue)).toEqual([true, false, true])
  })

  it('has one that waits for its location be tried again now', () => {
    const error = { kind: 'Network', message: 'Not mounted' } as TransferInfo['error']
    expect(canContinue({ ...transfer('1', 'a.zip', 0, 1), state: 'Queued', waitsUntil: null, error })).toBe(true)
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
    const transfers = [transfer('1', 'b-10.iso', 5, 10), transfer('2', 'a.zip', 1, 100), transfer('3', 'b-9.iso', 9, null)]

    expect(arrange(transfers, 'queue', 'newest').map((j) => j.id)).toEqual(['3', '2', '1'])
    expect(arrange(transfers, 'queue', 'oldest').map((j) => j.id)).toEqual(['1', '2', '3'])
    expect(arrange(transfers, 'queue', 'name').map((j) => j.id)).toEqual(['2', '3', '1'])
    expect(arrange(transfers, 'queue', 'size').map((j) => j.id)).toEqual(['2', '1', '3'])
    expect(search(transfers, ' B-').map((j) => j.id)).toEqual(['1', '3'])
    expect(search(transfers, ' ')).toHaveLength(3)
    expect(transfers.map((j) => j.id)).toEqual(['1', '2', '3'])
  })

  it('has the next to start first in the queue unless asked otherwise, and the newest in every other group', () => {
    const transfers = [transfer('1', 'a.zip', 0, 1), transfer('2', 'b.zip', 0, 1)]

    expect(arrange(transfers, 'queue', 'default').map((j) => j.id)).toEqual(['1', '2'])
    expect((['attention', 'in-progress', 'completed'] as const).map((group) => arrange(transfers, group, 'default')[0]!.id)).toEqual(['2', '2', '2'])
  })

  it('takes one that completed as new by when it did, and another by when it was added', () => {
    const transfers = [
      { ...transfer('old', 'a.zip', 1, 1), added: '2026-01-01T00:00:00+00:00', completed: '2026-01-05T00:00:00+00:00' },
      { ...transfer('new', 'b.zip', 1, 1), added: '2026-01-03T00:00:00+00:00', completed: '2026-01-04T00:00:00+00:00' },
      { ...transfer('waiting', 'c.zip', 0, 1), added: '2026-01-02T00:00:00+00:00', completed: null },
    ]

    expect(arrange(transfers, 'completed', 'newest').map((j) => j.id)).toEqual(['old', 'new', 'waiting'])
    expect(arrange(transfers, 'completed', 'oldest').map((j) => j.id)).toEqual(['waiting', 'new', 'old'])
  })
})
