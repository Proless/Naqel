import { computed, onScopeDispose, ref, watch } from 'vue'

const open = ref(0)

/** Whether a dialog, New or a transfer's details is open, whose buttons the notices keep off. */
export const dialogOpen = computed(() => open.value > 0)

/** Counts a dialog as open while it is, so the notices keep off it (useEndedNotices.ts, App.vue). */
export function useOpenDialog(isOpen: () => boolean): void {
  let counted = false
  function count(value: boolean): void {
    if (value === counted) return
    counted = value
    open.value += value ? 1 : -1
  }
  watch(isOpen, count, { immediate: true })
  onScopeDispose(() => count(false))
}
