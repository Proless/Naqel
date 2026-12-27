import { useToast } from '@nuxt/ui/composables'
import { useDocumentVisibility } from '@vueuse/core'
import { onScopeDispose, ref, shallowRef, watch, type Ref } from 'vue'
import { api, dataOf } from '../api/client'
import { t } from '../i18n'
import { pluginMessages } from '../i18n/plugins'
import { copyText } from '../lib/clipboard'
import { itemsChoices } from '../lib/inspections'
import { pagePrefix, type PageResponse } from '../lib/pages'
import type { SettingDraft } from '../lib/settings'
import { actionTitle, copiedText, fieldsOf, viewDrafts, viewValues, type PluginView, type Pressed, type ViewAction } from '../lib/views'
import { messageOf } from '../lib/errors'

/** How often a live page is asked for again while it's shown. */
export const PAGE_VIEW_MS = 2000

/**
 * A plugin's page: its view, asked for as it opens with nothing typed, what's typed in its fields and chosen of its
 * items, and its buttons, each pressed with them, one at a time; the plugin answers the view as it is then, or keeps
 * what's shown, and may hand links over (`handed`, for New) and say what happened (a toast); one that copies is done here,
 * without asking. A live page is asked for
 * again every {@link PAGE_VIEW_MS} while it's in sight and nothing's pressed, keeping what's shown when that fails;
 * why the first look failed is `failed`, and a button's failure a toast under its title.
 */
export function usePluginPage(pluginId: Ref<string>, page: Ref<string>, live: Ref<boolean>) {
  const toast = useToast()
  const visibility = useDocumentVisibility()
  const view = ref<PluginView | null>(null)
  const drafts = ref<SettingDraft[]>([])
  const chosen = ref<Record<string, string[]>>({})
  /** Why the page couldn't be shown, or null. */
  const failed = ref<string | null>(null)
  const loading = ref(false)
  /** The button pressed, by its key and the rows it's for, until the plugin answers. */
  const pressing = ref<Pressed | null>(null)
  /** The links the page handed over last, for New, each time anew, and the resolver they're for, or null for any. */
  const handed = shallowRef<{ links: readonly string[]; resolver: string | null }>({ links: [], resolver: null })
  let asking: AbortController | null = null
  let next: ReturnType<typeof setTimeout> | undefined
  // Which page it is, so what a button of another answers isn't shown on this one
  let opened = 0

  function halt(): void {
    clearTimeout(next)
    asking?.abort()
    asking = null
  }

  async function send(action: string | null, rows: string[], signal?: AbortSignal): Promise<PageResponse> {
    return dataOf(
      await api.POST('/api/v1/plugins/{pluginId}/pages/{page}', {
        params: { path: { pluginId: pluginId.value, page: page.value } },
        body: { values: viewValues(drafts.value, view.value, chosen.value), action, rows },
        signal,
      }),
    )
  }

  function take(response: PageResponse): void {
    if (response.view) {
      view.value = response.view
      drafts.value = viewDrafts(fieldsOf(response.view), pluginId.value, pagePrefix(page.value), drafts.value)
      chosen.value = itemsChoices(response.view, chosen.value)
    }
    if (response.links.length > 0) handed.value = { links: response.links, resolver: response.resolver }
    if (response.message) toast.add({ color: 'success', icon: 'i-lucide-circle-check', title: response.message })
  }

  // Again in a while, while it's live, in sight and nothing's pressed
  function schedule(): void {
    clearTimeout(next)
    if (live.value && view.value && visibility.value !== 'hidden' && !pressing.value) next = setTimeout(() => void show(), PAGE_VIEW_MS)
  }

  /** Shows the page as it is now, with what's typed: as it opens, again after failing, and while it's live. */
  async function show(): Promise<void> {
    halt()
    const asked = new AbortController()
    asking = asked
    const first = view.value === null
    if (first) loading.value = true
    try {
      const response = await send(null, [], asked.signal)
      if (asked.signal.aborted) return
      failed.value = null
      take(response)
    } catch (failure) {
      if (asked.signal.aborted) return
      // Once it's shown, what's there stays
      if (first) failed.value = messageOf(failure)
    } finally {
      if (asking === asked) {
        asking = null
        loading.value = false
        schedule()
      }
    }
  }

  function sayFailed(action: ViewAction, failure: unknown): void {
    toast.add({
      color: 'error',
      icon: 'i-lucide-circle-x',
      title: actionTitle(pluginId.value, pagePrefix(page.value), action),
      description: messageOf(failure),
    })
  }

  // At once, as a browser only lets a page copy right after a click
  async function copy(action: ViewAction, rows: string[]): Promise<void> {
    try {
      await copyText(copiedText(view.value, action, rows))
      toast.add({ color: 'success', icon: 'i-lucide-copy', title: t('views.copied') })
    } catch (failure) {
      sayFailed(action, failure)
    }
  }

  /** Presses a button, of the view or for a table's rows, with what's typed and chosen. */
  async function press(action: ViewAction, rows: string[] = []): Promise<void> {
    if (action.copies) return copy(action, rows)
    if (pressing.value) return
    halt()
    pressing.value = { action: action.key, rows }
    const on = opened
    try {
      const response = await send(action.key, rows)
      if (on === opened) take(response)
    } catch (failure) {
      if (on === opened) sayFailed(action, failure)
    } finally {
      if (on === opened) {
        pressing.value = null
        schedule()
      }
    }
  }

  /** Chooses of a block of items; one that changes what the page shows has it asked again. */
  function choose(key: string, ids: string[]): void {
    chosen.value = { ...chosen.value, [key]: ids }
    if (view.value?.refreshOn.includes(key)) void show()
  }

  /** Types in a field; one that changes what the page shows has it asked again. */
  function type(draft: SettingDraft, value: string): void {
    if (draft.value === value) return
    draft.value = value
    if (view.value?.refreshOn.includes(draft.definition.key)) void show()
  }

  // Another page starts afresh
  watch(
    [pluginId, page],
    () => {
      halt()
      opened++
      pressing.value = null
      view.value = null
      drafts.value = []
      chosen.value = {}
      failed.value = null
      handed.value = { links: [], resolver: null }
      // Its plugin isn't known yet
      if (pluginId.value) void show()
      else loading.value = true
    },
    { immediate: true },
  )

  // Out of sight it rests; back in sight, a live page shows what's new at once
  watch(visibility, (seen) => {
    if (seen === 'hidden') {
      clearTimeout(next)
    } else if (live.value && view.value && !pressing.value && !asking) {
      void show()
    }
  })
  watch(live, schedule)

  // The page can answer before its plugin's translations are here, and the language can change: its fields are worded
  // anew, keeping what's typed
  watch(pluginMessages, () => {
    if (view.value) drafts.value = viewDrafts(fieldsOf(view.value), pluginId.value, pagePrefix(page.value), drafts.value)
  })

  onScopeDispose(halt)

  return { view, drafts, chosen, failed, loading, pressing, handed, show, press, choose, type }
}
