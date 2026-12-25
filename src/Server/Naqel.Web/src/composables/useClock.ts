import { createSharedComposable, useIntervalFn } from '@vueuse/core'
import { shallowRef } from 'vue'

/** The time, for what says how long ago or until something is: one clock for all of them, moving on every half minute. */
export const useClock = createSharedComposable(() => {
  const now = shallowRef(new Date())
  useIntervalFn(() => (now.value = new Date()), 30_000)
  return now
})
