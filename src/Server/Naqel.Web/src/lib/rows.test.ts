import { describe, expect, it } from 'vitest'
import { rowsInView } from './rows'

describe('the rows of a long table that are drawn', () => {
  it('are those in view, with a few more on either side', () => {
    expect(rowsInView(5000, 50, 100_000, 900, 10)).toEqual({ start: 1990, end: 2028, before: 99_500, after: 148_600 })
  })

  it('start with the first at the top, also while the table is below the top of the window', () => {
    expect(rowsInView(5000, 50, 0, 900, 10)).toEqual({ start: 0, end: 28, before: 0, after: 248_600 })
    expect(rowsInView(5000, 50, -400, 900, 10)).toEqual({ start: 0, end: 20, before: 0, after: 249_000 })
  })

  it('end with the last, and are all of a short table', () => {
    expect(rowsInView(100, 50, 4500, 900, 10)).toEqual({ start: 80, end: 100, before: 4000, after: 0 })
    expect(rowsInView(3, 50, -400, 900)).toEqual({ start: 0, end: 3, before: 0, after: 0 })
    expect(rowsInView(0, 50, -400, 900)).toEqual({ start: 0, end: 0, before: 0, after: 0 })
  })

  it('take as much room together as all of them would, wherever it is scrolled to', () => {
    for (const above of [-300, 0, 37, 4810, 249_100, 260_000]) {
      const { start, end, before, after } = rowsInView(5000, 50, above, 900)
      expect(before + (end - start) * 50 + after).toBe(250_000)
      expect(end).toBeGreaterThanOrEqual(start)
    }
  })
})
