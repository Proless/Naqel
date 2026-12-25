import { useEventListener, useResizeObserver } from '@vueuse/core'
import { computed, onMounted, ref, type Ref } from 'vue'
import { rowsInView } from '../lib/rows'

/**
 * The rows of a long table to draw while the page scrolls, however many it has: those in view, as every row more makes the
 * page slower. The rows are in body, each marked data-row and as high as the others.
 */
export function useRowsInView(body: Ref<HTMLElement | null>, count: () => number) {
  // Until the first row is measured
  const height = ref(48)
  const above = ref(0)
  const room = ref(window.innerHeight)

  function measure(): void {
    if (!body.value) return
    above.value = -body.value.getBoundingClientRect().top
    room.value = window.innerHeight
    height.value = body.value.querySelector('[data-row]')?.getBoundingClientRect().height || height.value
  }
  onMounted(measure)
  useEventListener(window, ['scroll', 'resize'], measure, { passive: true })
  // The page's width changes how high a row is, and what's above the table where it starts
  useResizeObserver(body, measure)

  return computed(() => rowsInView(count(), height.value, above.value, room.value))
}
