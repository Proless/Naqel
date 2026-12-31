import { describe, expect, it } from 'vitest'
import type { TransferInfo } from '../api/client'
import { MOST_SEGMENTS, segmentsOf } from './parts'

const part = (start: number, length: number | null, transferred: number) => ({ start, length, transferred, state: 'Running' })
const transfer = (...files: ReturnType<typeof part>[][]) => ({ progress: { files: files.map((parts, index) => ({ path: '', name: `${index}`, parts })) } }) as unknown as TransferInfo

describe("a transfer's progress in its parts", () => {
  it('has a segment for each, in the order they are in the file', () => {
    expect(segmentsOf(transfer([part(100, 50, 10), part(0, 100, 100)]))).toEqual([
      { size: 100, transferred: 100 },
      { size: 50, transferred: 10 },
    ])
  })

  it('is one line without them: in one piece, of several files, or of a size that is not known', () => {
    expect(segmentsOf(transfer([part(0, 100, 10)]))).toEqual([])
    expect(segmentsOf(transfer([part(0, 10, 1), part(10, 10, 1)], [part(0, 10, 1)]))).toEqual([])
    expect(segmentsOf(transfer([part(0, 10, 1), part(10, null, 1)]))).toEqual([])
    expect(segmentsOf(transfer())).toEqual([])
  })

  it('joins what is done beside each other where there are too many to tell apart', () => {
    const many = Array.from({ length: MOST_SEGMENTS + 6 }, (_, index) => part(index * 10, 10, index < 20 ? 10 : 5))
    const segments = segmentsOf(transfer(many))

    expect(segments).toHaveLength(MOST_SEGMENTS + 6 - 19)
    expect(segments[0]).toEqual({ size: 200, transferred: 200 })
    // Still too many: one line says more
    expect(segmentsOf(transfer(Array.from({ length: 200 }, (_, index) => part(index * 10, 10, 5))))).toEqual([])
  })
})
