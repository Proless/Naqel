import { computed, onScopeDispose, reactive, watch, type Ref } from 'vue'
import { api, dataOf, NaqelError } from '../api/client'
import { pluginMessages } from '../i18n/plugins'
import { inspectionDrafts, inspectionValues, itemsChoices, mayBePage, nothingChosen, transfersForEach } from '../lib/inspections'
import type { NewTransfer } from '../lib/jobs'
import type { SettingDraft } from '../lib/settings'
import { fieldsOf, separableItems, type ItemsBlock, type PluginView } from '../lib/views'
import { messageOf } from '../lib/errors'
import { useResolvers } from '../stores/resolvers'
import type { useLinkResolvers } from './useLinkResolvers'

/** A link in New, as its resolver sees it: looked at, found, or why not. */
export interface InspectedLinkState {
  link: string
  looking: boolean
  /** Whether looking takes long enough to say so; most links are answered at once. */
  slow: boolean
  /** The resolver that looked at it, once it's known. */
  resolver: string | null
  /** What the resolver shows of it, such as a video's title and picture and what to choose of it. */
  view: PluginView | null
  /** The fields it asks for. */
  drafts: SettingDraft[]
  /** What's chosen of each of the view's blocks of items, by key. */
  chosen: Record<string, string[]>
  /** Whether each item chosen gets a transfer of its own, where that can be, instead of one for all. */
  each: boolean
  error: string | null
  /** The service to sign in to before it can be read */
  signInTo: string | null
  /** The resolver the user chose for this link alone. */
  asked: string | null
  /** Why one that was only tried on it found nothing, after which the link is again the other's. */
  nothing: { resolver: string; reason: string } | null
}

// Not at each key, and as many at once as yt-dlp looks at; a hundred links pasted take their turns
const TYPING_MS = 500
const SLOW_MS = 300
const AT_ONCE = 3

/**
 * Has the links in New looked at as they're typed, each once: by the resolver chosen for it, or for all, or the one that takes
 * it. A link to what may be a web page, which none knows, can be looked at by one that takes any link, once the user says so.
 * Looking stops for a link that's gone, and for all of them once New closes or another resolver is chosen for all.
 */
export function useLinkInspections(links: Ref<string[]>, resolver: Ref<string | undefined>, active: Ref<boolean>, takersOf: ReturnType<typeof useLinkResolvers>['takersOf']) {
  const resolvers = useResolvers()
  const byLink = reactive(new Map<string, InspectedLinkState>())
  const running = new Map<string, AbortController>()
  let waiting: { link: string; stop: AbortController }[] = []
  let atWork = 0
  let typing: ReturnType<typeof setTimeout> | undefined

  function forget(link: string): void {
    running.get(link)?.abort()
    running.delete(link)
    byLink.delete(link)
  }

  function look(link: string): void {
    const state = byLink.get(link)
    if (!state) return
    running.get(link)?.abort()
    const stop = new AbortController()
    running.set(link, stop)
    state.looking = true
    state.slow = false
    state.error = null
    state.signInTo = null
    setTimeout(() => {
      if (state.looking && running.get(link) === stop) state.slow = true
    }, SLOW_MS)
    waiting.push({ link, stop })
    work()
  }

  function work(): void {
    waiting = waiting.filter((next) => !next.stop.signal.aborted)
    while (atWork < AT_ONCE && waiting.length > 0) {
      const { link, stop } = waiting.shift()!
      atWork++
      void inspect(link, stop).finally(() => {
        atWork--
        work()
      })
    }
  }

  // The fields for a link, in its plugin's words, keeping what was chosen
  function draft(state: InspectedLinkState): void {
    const by = state.resolver ?? ''
    const fields = state.view ? fieldsOf(state.view) : resolvers.jobSettingsOf(by)
    state.drafts = inspectionDrafts(fields, resolvers.wordsOf(by), state.drafts)
    state.chosen = itemsChoices(state.view, state.chosen)
  }

  // What a link's transfer is added with, and what the resolver is asked to look again with
  const valuesOf = (state: InspectedLinkState) => inspectionValues(state.drafts, state.view, state.chosen)

  async function inspect(link: string, stop: AbortController): Promise<void> {
    const state = byLink.get(link)
    if (!state) return
    try {
      const found = dataOf(
        await api.POST('/api/v1/jobs/inspect', { body: { reference: link, resolver: state.asked ?? resolver.value, settings: valuesOf(state) }, signal: stop.signal }),
      )
      if (stop.signal.aborted) return
      state.resolver = found.resolver
      state.view = found.view
      draft(state)
    } catch (failure) {
      if (stop.signal.aborted) return
      const reason = messageOf(failure)
      state.signInTo = failure instanceof NaqelError ? failure.service : null
      if (state.asked && !state.signInTo && !takersOf(link).includes(state.asked)) {
        // Only tried on it: it goes on as it was before
        state.nothing = { resolver: state.asked, reason }
        state.asked = null
      } else {
        state.resolver = state.asked ?? resolver.value ?? state.resolver
        state.error = reason
      }
    }
    state.looking = false
    state.slow = false
  }

  function sync(): void {
    for (const link of links.value) {
      if (byLink.has(link)) continue
      byLink.set(link, { link, looking: true, slow: false, resolver: null, view: null, drafts: [], chosen: {}, each: false, error: null, signInTo: null, asked: null, nothing: null })
      look(link)
    }
  }

  // The resolver that can look at a link for videos, where Naqel's own, which takes it, knows nothing of what may be a web page
  function offerOf(state: InspectedLinkState): string | null {
    const direct = resolver.value === undefined && !state.asked && !state.looking && !state.error && !state.view && resolvers.all.some((each) => each.name === state.resolver && each.pluginId === null)
    return direct && mayBePage(state.link) ? (resolvers.all.find((each) => each.anyLink)?.name ?? null) : null
  }

  function ask(link: string, name: string | null): void {
    const state = byLink.get(link)
    if (!state) return
    Object.assign(state, { asked: name, nothing: null, view: null, drafts: [], chosen: {} })
    look(link)
  }

  // New can open with links before the resolvers and the plugins' translations are here, and the language can change
  watch([pluginMessages, () => resolvers.all.map((each) => each.name).join()], () => [...byLink.values()].filter((state) => state.resolver).forEach(draft))
  watch([active, resolver], () => [...byLink.keys()].forEach(forget))
  watch([links, resolver, active], () => {
    clearTimeout(typing)
    const now = active.value ? links.value : []
    ;[...byLink.keys()].filter((link) => !now.includes(link)).forEach(forget)
    if (now.some((link) => !byLink.has(link))) typing = setTimeout(sync, TYPING_MS)
  }, { immediate: true })
  onScopeDispose(() => {
    clearTimeout(typing)
    ;[...byLink.keys()].forEach(forget)
  })

  return {
    /** The links there's something to show of, in their order: what was found, what to choose, a resolver too, why not, or that it takes a while */
    shown: computed(() => links.value.flatMap((link) => {
      const state = byLink.get(link)
      return state && (state.view || state.drafts.length > 0 || state.error || state.slow || state.asked || offerOf(state) || takersOf(link).length > 1) ? [state] : []
    })),
    /** Has a link looked at again, with what's chosen for it now */
    look,
    offerOf,
    /** Has another resolver look at a link, which it then goes to, or, for null, the one it goes to by itself again */
    ask,
    /** The first link with a block of items of which nothing is chosen, which can't be added so */
    unchosen: (): { link: string; block: ItemsBlock; pluginId: string | null } | undefined => {
      for (const link of links.value) {
        const state = byLink.get(link)
        const block = state ? nothingChosen(state.view, state.chosen) : undefined
        if (state && block) return { link, block, pluginId: state.resolver ? resolvers.wordsOf(state.resolver) : null }
      }
      return undefined
    },
    /**
     * What's added for a link: one transfer, with what's chosen for it, by its resolver, and the resolver the user chose for it
     * alone; or one for each item chosen.
     */
    transfersOf: (link: string): NewTransfer[] => {
      const state = byLink.get(link)
      if (!state) return [{ reference: link }]
      const block = state.each ? separableItems(state.view) : undefined
      if (state.resolver && block) return transfersForEach(state.resolver, state.drafts, block, state.chosen[block.key] ?? [])
      const values = valuesOf(state)
      return [{ reference: link, resolver: state.asked ?? undefined, settings: state.resolver && Object.keys(values).length > 0 ? { [state.resolver]: values } : undefined }]
    },
  }
}
