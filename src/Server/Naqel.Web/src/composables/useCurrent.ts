import { useRoute } from 'vue-router'
import { useWide } from './useWide'

/** Whether an address's section is the one shown: its page, one below it, or one that belongs to it (`meta.parent`). */
export function useCurrent() {
  const route = useRoute()
  const wide = useWide()
  return (to: string): boolean => {
    const { parent } = route.meta
    return route.path === to || route.path.startsWith(`${to}/`) || (parent?.to === to && !(parent.narrow && wide.value))
  }
}
