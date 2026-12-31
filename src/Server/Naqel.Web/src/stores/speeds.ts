import { defineStore } from 'pinia'
import { shallowRef } from 'vue'
import { api, dataOf } from '../api/client'
import type { NaqelEvent } from '../api/events'
import { isMoving } from '../lib/format'
import { withSpeed, type Speed } from '../lib/speeds'
import { useTransfers } from './transfers'

/**
 * How fast the transfers went together over the last five minutes: listed when they're first needed, as the server keeps
 * them, then from the events.
 */
export const useSpeeds = defineStore('speeds', () => {
  const store = useTransfers()
  const all = shallowRef<Speed[]>([])
  let loaded = false
  // How far the server's clock, which the speeds have, is ahead of this browser's
  let ahead = 0

  async function load(): Promise<void> {
    const speeds = dataOf(await api.GET('/api/v1/transfers/speed'))
    all.value = speeds.map(({ time, bytesPerSecond }) => ({ time: Date.parse(time), bytesPerSecond }))
    loaded = true
  }

  return {
    all,
    load,
    /** The time by the server's clock. */
    now: () => Date.now() + ahead,
    /** Takes in what the transfers' store has made of an event, or lists them again after the connection was lost. */
    take(event: NaqelEvent | null): void {
      if (!loaded) return
      if (event === null) {
        void load().catch(() => undefined)
      } else if (event.type === 'progress' || (event.type === 'transfer' && [event.transfer.state, event.previousState].some((state) => state && isMoving(state)))) {
        const time = Date.parse(event.time)
        ahead = time - Date.now()
        all.value = withSpeed(all.value, time, store.activity.bytesPerSecond)
      }
    },
  }
})
