import type { TransferInfo } from '../api/client'

/** A stretch of a transfer's progress: how big it is, and how much of it is there. */
export interface Segment {
  size: number
  transferred: number
}

/** As many as can be told apart in a row's progress. */
export const MOST_SEGMENTS = 24

/**
 * A transfer's progress in its real parts, in the order they're in its file; what's done and beside each other as one,
 * where there are too many to tell apart. Empty for a transfer without parts, whose progress is one line: one of several
 * files, one moved in one piece, or one whose size isn't known.
 */
export function segmentsOf(transfer: Pick<TransferInfo, 'progress'>): Segment[] {
  const { files } = transfer.progress
  const parts = files.length === 1 ? [...files[0]!.parts].sort((a, b) => a.start - b.start) : []
  if (parts.length < 2 || parts.some((part) => part.length === null)) return []
  const segments = parts.map((part) => ({ size: part.length!, transferred: Math.min(part.transferred, part.length!) }))
  const fewer = segments.length > MOST_SEGMENTS ? joinDone(segments) : segments
  return fewer.length > 1 && fewer.length <= MOST_SEGMENTS ? fewer : []
}

function joinDone(segments: Segment[]): Segment[] {
  const joined: Segment[] = []
  for (const segment of segments) {
    const last = joined.at(-1)
    if (last && last.transferred >= last.size && segment.transferred >= segment.size) {
      joined[joined.length - 1] = { size: last.size + segment.size, transferred: last.transferred + segment.transferred }
    } else {
      joined.push(segment)
    }
  }
  return joined
}
