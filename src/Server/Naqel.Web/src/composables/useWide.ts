import { useMediaQuery } from '@vueuse/core'

/** Whether there's room for the side bar, 1024px; below that, the sections are a bar at the bottom. */
export const useWide = () => useMediaQuery('(min-width: 1024px)')
