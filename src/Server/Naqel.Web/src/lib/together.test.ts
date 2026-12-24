import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { together } from './together'

describe('items that come fast', () => {
  beforeEach(() => void vi.useFakeTimers())
  afterEach(() => void vi.useRealTimers())

  it('are handed on together after the first, in their order, and one that comes alone at once', () => {
    const handed: number[][] = []
    const items = together<number>((some) => handed.push(some), 100)

    ;[1, 2, 3].forEach(items.add)
    expect(handed).toEqual([[1]])
    vi.advanceTimersByTime(99)
    items.add(4)
    expect(handed).toEqual([[1]])
    vi.advanceTimersByTime(1)
    expect(handed).toEqual([[1], [2, 3, 4]])

    vi.advanceTimersByTime(1_000)
    items.add(5)
    expect(handed).toEqual([[1], [2, 3, 4], [5]])
  })

  it('are forgotten once stopped, and it goes on with new ones', () => {
    const handed: number[][] = []
    const items = together<number>((some) => handed.push(some), 100)
    items.add(1)
    items.add(2)
    items.stop()
    vi.advanceTimersByTime(1_000)
    expect(handed).toEqual([[1]])
    items.add(3)
    expect(handed).toEqual([[1], [3]])
  })
})
