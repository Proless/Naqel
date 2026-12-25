import { describe, expect, it } from 'vitest'
import { SPEEDS_EVERY, SPEEDS_FOR, speedAt, speedPoints, withSpeed, type Speed } from './speeds'

const at = 1_000_000_000

describe('how fast the transfers went', () => {
  it('is kept every two seconds, the last one as new as can be, for five minutes', () => {
    let speeds: Speed[] = withSpeed([], at, 10)
    speeds = withSpeed(speeds, at + 500, 20)
    expect(speeds).toEqual([{ time: at, bytesPerSecond: 20 }])
    speeds = withSpeed(speeds, at + SPEEDS_EVERY, 30)
    expect(speeds.map((speed) => speed.bytesPerSecond)).toEqual([20, 30])
    speeds = withSpeed(speeds, at + SPEEDS_FOR + 1, 40)
    expect(speeds.map((speed) => speed.bytesPerSecond)).toEqual([30, 40])
  })

  it('is known at a time from the last one before it', () => {
    const speeds = [{ time: at, bytesPerSecond: 10 }, { time: at + 10_000, bytesPerSecond: 0 }]
    expect([at - 1, at, at + 9_999, at + 10_000, at + 60_000].map((time) => speedAt(speeds, time))).toEqual([0, 10, 10, 0, 0])
  })

  it('is a line from five minutes ago to now, from nothing at its bottom to the fastest at its top', () => {
    const start = at - SPEEDS_FOR
    const points = speedPoints([{ time: start + SPEEDS_FOR / 2, bytesPerSecond: 50 }, { time: at - 1000, bytesPerSecond: 100 }], at, 100, 20)

    expect(points[0]).toEqual({ x: 0, y: 20 })
    expect(points.at(-1)).toEqual({ x: 100, y: 0 })
    // It goes up when it does, not all along before
    expect(points).toContainEqual({ x: 50, y: 20 })
    expect(points).toContainEqual({ x: 50, y: 10 })
  })

  it('is a line along the bottom while there was none', () => {
    expect(speedPoints([], at, 100, 20)).toEqual([{ x: 0, y: 20 }, { x: 100, y: 20 }])
  })
})
