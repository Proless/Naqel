import { computed, onScopeDispose, shallowReactive, watch, type Ref } from 'vue'
import { choicesFor } from '../lib/resolvers'
import { useResolvers, type LinkResolvers } from '../stores/resolvers'

// Not at each key; it asks the server for a quick look at the links alone
const TYPING_MS = 200

/**
 * The resolvers each link in New can go to, found as the links are typed, all of them at once, and anew when the resolvers
 * change, as when a plugin was installed or an account's order moved.
 */
export function useLinkResolvers(links: Ref<string[]>, active: Ref<boolean>) {
  const resolvers = useResolvers()
  const found = shallowReactive(new Map<string, LinkResolvers>())
  let typing: ReturnType<typeof setTimeout> | undefined
  let asking: AbortController | undefined

  async function find(): Promise<void> {
    const missing = links.value.filter((link) => !found.has(link))
    if (missing.length === 0) return
    const stop = (asking = new AbortController())
    try {
      const answers = await resolvers.find(missing, stop.signal)
      if (!stop.signal.aborted) missing.forEach((link, i) => found.set(link, answers[i]!))
    } catch {
      // Without them there's nothing to choose from but Automatic; the links can be added all the same
    }
  }
  function later(ms: number): void {
    clearTimeout(typing)
    asking?.abort()
    if (active.value) typing = setTimeout(() => void find(), ms)
  }

  watch([links, active], () => later(TYPING_MS), { immediate: true })
  watch(
    () => resolvers.all,
    () => {
      found.clear()
      later(0)
    },
  )
  onScopeDispose(() => {
    clearTimeout(typing)
    asking?.abort()
  })

  const choicesOf = (link: string): string[] => choicesFor(link, found.get(link), resolvers.all)
  const takes = (link: string, name: string): boolean => found.get(link)?.names.includes(name) ?? false
  return {
    /** The names of the resolvers that take a link, to choose from for it alone; not of those that can only be tried on it */
    takersOf: (link: string): string[] => choicesOf(link).filter((name) => takes(link, name)),
    /** The one a link goes to while none is chosen */
    automaticOf: (link: string): string | null => found.get(link)?.automatic ?? null,
    /** Those of any of the links, in the resolvers' order */
    choices: computed(() => {
      const names = new Set(links.value.flatMap(choicesOf))
      return resolvers.all.filter((each) => names.has(each.name)).map((each) => each.name)
    }),
    /** Whether every link's are known */
    known: computed(() => links.value.every((link) => found.has(link))),
  }
}
