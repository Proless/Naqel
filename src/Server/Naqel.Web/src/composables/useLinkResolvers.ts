import { computed, onScopeDispose, shallowReactive, watch, type Ref } from 'vue'
import { choicesFor } from '../lib/resolvers'
import { useResolvers, type LinkResolvers } from '../stores/resolvers'

/**
 * The resolvers each link in New can go to, found as the links are added to it, all of them at once, which is a quick look at
 * the links alone, and anew when the resolvers change, as when a plugin was installed or an account's order moved.
 */
export function useLinkResolvers(links: Ref<string[]>) {
  const resolvers = useResolvers()
  const found = shallowReactive(new Map<string, LinkResolvers>())
  let asking: AbortController | undefined

  async function find(): Promise<void> {
    asking?.abort()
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

  watch(links, () => void find(), { immediate: true })
  watch(
    () => resolvers.all,
    () => {
      found.clear()
      void find()
    },
  )
  onScopeDispose(() => asking?.abort())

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
