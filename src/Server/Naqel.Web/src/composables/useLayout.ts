import { breakpointsTailwind, useBreakpoints, useLocalStorage } from '@vueuse/core'
import { computed, ref } from 'vue'

const breakpoints = useBreakpoints({ sm: breakpointsTailwind.sm, lg: breakpointsTailwind.lg })
// The user's choice, kept in this browser; until there's one, the side bar is folded on medium screens
const folded = useLocalStorage<boolean | null>('naqel-sidebar-collapsed', null, { serializer: { read: (v) => (v === 'null' ? null : v === 'true'), write: String } })
const drawerOpen = ref(false)

/**
 * The side bar: a drawer on small screens (< 640px), folded to its icons on medium ones (640–1024px) unless the user
 * opened it, and as the user left it on large ones.
 */
export function useLayout() {
  const small = breakpoints.smaller('sm')
  const medium = breakpoints.between('sm', 'lg')
  const collapsed = computed(() => !small.value && (folded.value ?? medium.value))
  return {
    small,
    collapsed,
    drawerOpen,
    toggleCollapsed() {
      folded.value = !collapsed.value
    },
  }
}
