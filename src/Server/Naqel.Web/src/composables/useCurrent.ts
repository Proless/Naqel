import { useRoute } from 'vue-router'

/** Whether an address's section is the one shown: its page, one below it, or one that belongs to it (`meta.parent`). */
export function useCurrent() {
  const route = useRoute()
  return (to: string): boolean => route.path === to || route.path.startsWith(`${to}/`) || route.meta.parent?.to === to
}
