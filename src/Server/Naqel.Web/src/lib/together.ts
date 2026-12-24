/**
 * Hands items on together where they come fast: the first at once, and those that come within `ms` after it in one go, in their
 * order. What's drawn for them is then drawn once, not for each, as when a hundred transfers were added.
 */
export function together<T>(handle: (items: T[]) => void, ms: number): { add(item: T): void; stop(): void } {
  let waiting: T[] = []
  let timer: ReturnType<typeof setTimeout> | undefined

  function handOn(): void {
    timer = undefined
    if (waiting.length === 0) return
    const items = waiting
    waiting = []
    timer = setTimeout(handOn, ms)
    handle(items)
  }

  return {
    add(item) {
      waiting.push(item)
      if (timer === undefined) handOn()
    },
    /** Forgets those that wait */
    stop() {
      clearTimeout(timer)
      timer = undefined
      waiting = []
    },
  }
}
