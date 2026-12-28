import { computed, onScopeDispose, ref, watch, type Ref } from 'vue'

const open = ref(0)

/** Whether a dialog, New or a transfer's details is open, whose buttons the notices keep off. */
export const dialogOpen = computed(() => open.value > 0)

/**
 * Counts a dialog as open while it is, so the notices keep off it (useEndedNotices.ts, App.vue). What it returns is the
 * dialog's `key`, another each time it opens: a dialog's place in the page is where it was first drawn, open or not, and
 * the last lies on top, so one that opens is drawn anew, over all that are open already.
 */
export function useOpenDialog(isOpen: () => boolean): Readonly<Ref<number>> {
  const opened = ref(0)
  let counted = false
  function count(value: boolean): void {
    if (value === counted) return
    counted = value
    open.value += value ? 1 : -1
    if (value) opened.value++
  }
  watch(isOpen, count, { immediate: true })
  onScopeDispose(() => count(false))
  return opened
}
