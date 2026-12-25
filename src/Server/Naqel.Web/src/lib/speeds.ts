/** How fast all transfers together went from a time on, in milliseconds since 1970 by the server's clock, until the next. */
export interface Speed {
  time: number
  bytesPerSecond: number
}

/** How far back the speeds go, and the time between two, as the server keeps them. */
export const SPEEDS_FOR = 5 * 60_000
export const SPEEDS_EVERY = 2_000

/** The speeds with the one now: a new one, or within two seconds in place of the last, so that's as new as can be. */
export function withSpeed(speeds: readonly Speed[], time: number, bytesPerSecond: number): Speed[] {
  const kept = speeds.filter((speed) => speed.time >= time - SPEEDS_FOR)
  const last = kept.at(-1)
  return last && time - last.time < SPEEDS_EVERY ? [...kept.slice(0, -1), { ...last, bytesPerSecond }] : [...kept, { time, bytesPerSecond }]
}

/** How fast it went at a time; nothing before the first, as nothing was transferred. */
export function speedAt(speeds: readonly Speed[], time: number): number {
  return speeds.filter((speed) => speed.time <= time).at(-1)?.bytesPerSecond ?? 0
}

/** The speeds of the last five minutes as a graph: the line's points, from the bottom, 0, to the top, the fastest. */
export function speedPoints(speeds: readonly Speed[], now: number, width: number, height: number): { x: number; y: number }[] {
  const from = now - SPEEDS_FOR
  const shown = speeds.filter((speed) => speed.time >= from && speed.time <= now)
  const most = Math.max(...shown.map((speed) => speed.bytesPerSecond), 1)
  const points: { x: number; y: number }[] = []
  const add = (time: number, bytesPerSecond: number) =>
    points.push({ x: round(((time - from) / SPEEDS_FOR) * width), y: round(height - (bytesPerSecond / most) * height) })

  let before: Speed = { time: from, bytesPerSecond: speedAt(speeds, from) }
  add(from, before.bytesPerSecond)
  for (const speed of shown) {
    // It went on as it was until then, rather than towards it all along, such as after a while with nothing to transfer
    if (speed.time - before.time > 2 * SPEEDS_EVERY) add(speed.time, before.bytesPerSecond)
    add(speed.time, speed.bytesPerSecond)
    before = speed
  }
  add(now, before.bytesPerSecond)
  return points
}

const round = (value: number) => Math.round(value * 10) / 10
