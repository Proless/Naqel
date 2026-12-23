import { computed, onScopeDispose, reactive, watch, type Ref } from 'vue'
import { api, dataOf, NaqelError } from '../api/client'
import { pluginMessages } from '../i18n/plugins'
import { inspectionDrafts, inspectionValues, itemsChoices, mayBePage, nothingChosen } from '../lib/inspections'
import type { SettingDraft } from '../lib/settings'
import { fieldsOf, type ItemsBlock, type PluginView } from '../lib/views'
import { useEngines } from '../stores/engines'

/** A link in New, as its engine sees it: looked at, found, or why not. */
export interface InspectedLinkState {
  link: string
  looking: boolean
  /** Whether looking takes long enough to say so; most links are answered at once. */
  slow: boolean
  /** The engine that takes it, once it's known. */
  engine: string | null
  /** What the engine shows of it, such as a video's title and picture and what to choose of it. */
  view: PluginView | null
  /** The fields it asks for. */
  drafts: SettingDraft[]
  /** What's chosen of each of the view's blocks of items, by key. */
  chosen: Record<string, string[]>
  error: string | null
  /** The service to sign in to before it can be read */
  signInTo: string | null
  /** The engine the user had look at it, one that takes any link, instead of the one that takes it. */
  asked: string | null
  /** Why that one found nothing, after which the link is again the other's. */
  nothing: { engine: string; reason: string } | null
}

// Not at each key, and as many at once as an engine looks at; a hundred links pasted take their turns
const TYPING_MS = 500
const SLOW_MS = 300
const AT_ONCE = 3

/**
 * Has the engines look at the links in New as they're typed, each once: the engine chosen, or the one that takes each. A
 * link to what may be a web page, which no engine knows, can be looked at by one that takes any link, once the user says so.
 * Looking stops for a link that's gone, and for all of them once New closes or another engine is chosen.
 */
export function useLinkInspections(links: Ref<string[]>, engine: Ref<string | undefined>, active: Ref<boolean>) {
  const engines = useEngines()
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
    const by = engines.all.find((each) => each.name === state.engine)
    const fields = state.view ? fieldsOf(state.view) : (by?.jobSettings ?? [])
    state.drafts = inspectionDrafts(fields, by?.pluginId ?? null, state.drafts)
    state.chosen = itemsChoices(state.view, state.chosen)
  }

  // What a link's transfer is added with, and what the engine is asked to look again with
  const valuesOf = (state: InspectedLinkState) => inspectionValues(state.drafts, state.view, state.chosen)

  async function inspect(link: string, stop: AbortController): Promise<void> {
    const state = byLink.get(link)
    if (!state) return
    try {
      const found = dataOf(
        await api.POST('/api/v1/jobs/inspect', { body: { reference: link, engine: engine.value ?? state.asked ?? undefined, settings: valuesOf(state) }, signal: stop.signal }),
      )
      if (stop.signal.aborted) return
      state.engine = found.engine
      state.view = found.view
      draft(state)
    } catch (failure) {
      if (stop.signal.aborted) return
      const reason = failure instanceof Error ? failure.message : String(failure)
      state.signInTo = failure instanceof NaqelError ? failure.service : null
      if (state.asked && !state.signInTo) {
        // It goes on as it was before
        state.nothing = { engine: state.asked, reason }
        state.asked = null
      } else {
        state.error = reason
      }
    }
    state.looking = false
    state.slow = false
  }

  function sync(): void {
    for (const link of links.value) {
      if (byLink.has(link)) continue
      byLink.set(link, { link, looking: true, slow: false, engine: null, view: null, drafts: [], chosen: {}, error: null, signInTo: null, asked: null, nothing: null })
      look(link)
    }
  }

  // The engine that can look at a link for videos, where the one that takes it knows nothing of what may be a web page
  function offerOf(state: InspectedLinkState): string | null {
    const direct = engine.value === undefined && !state.looking && !state.error && !state.view && engines.all.some((each) => each.name === state.engine && each.pluginId === null)
    return direct && mayBePage(state.link) ? (engines.all.find((each) => each.capabilities.anyLink)?.name ?? null) : null
  }

  function ask(link: string, name: string | null): void {
    const state = byLink.get(link)
    if (!state) return
    Object.assign(state, { asked: name, nothing: null, view: null, drafts: [], chosen: {} })
    look(link)
  }

  // New can open with links before the engines and the plugins' translations are here, and the language can change
  watch([pluginMessages, () => engines.all.map((each) => each.name).join()], () => [...byLink.values()].filter((state) => state.engine).forEach(draft))
  watch([active, engine], () => [...byLink.keys()].forEach(forget))
  watch([links, engine, active], () => {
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
    /** The links there's something to show of, in their order: what was found, what to choose, why not, or that it takes a while */
    shown: computed(() => links.value.flatMap((link) => {
      const state = byLink.get(link)
      return state && (state.view || state.drafts.length > 0 || state.error || state.slow || state.asked || offerOf(state)) ? [state] : []
    })),
    /** Has a link looked at again, with what's chosen for it now */
    look,
    offerOf,
    /** Has an engine that takes any link look at one, or, for null, the one that takes it again */
    ask,
    /** The engine the user had look at a link, which its transfer is for then */
    askedOf: (link: string): string | undefined => byLink.get(link)?.asked ?? undefined,
    /** The first link with a block of items of which nothing is chosen, which can't be added so */
    unchosen: (): { link: string; block: ItemsBlock; pluginId: string | null } | undefined => {
      for (const link of links.value) {
        const state = byLink.get(link)
        const block = state ? nothingChosen(state.view, state.chosen) : undefined
        if (state && block) return { link, block, pluginId: state.engine ? engines.pluginOf(state.engine) : null }
      }
      return undefined
    },
    /** What a link's transfer is added with, by its engine */
    settingsOf: (link: string): Record<string, Record<string, string>> | undefined => {
      const state = byLink.get(link)
      const values = state ? valuesOf(state) : {}
      return state?.engine && Object.keys(values).length > 0 ? { [state.engine]: values } : undefined
    },
  }
}
