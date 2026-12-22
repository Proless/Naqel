import { useDocumentVisibility } from '@vueuse/core'
import { onScopeDispose, ref, watch, type Ref } from 'vue'
import { api, dataOf } from '../api/client'
import type { PluginView } from '../lib/views'

/** How often a transfer's view is asked for again while it's shown. */
export const JOB_VIEW_MS = 2000

/**
 * What a transfer's engine shows of it now, such as a torrent's peers and trackers, asked for again every
 * {@link JOB_VIEW_MS} while `active` (its details are open, for an engine that has views) and the page is in sight,
 * one question at a time. It keeps the last view when asking fails, with why, and while the page is out of sight;
 * another transfer, or the details opened again, starts afresh.
 */
export function useJobView(jobId: Ref<string | null>, active: Ref<boolean>) {
  const view = ref<PluginView | null>(null)
  const error = ref<string | null>(null)
  const visibility = useDocumentVisibility()
  let stop: AbortController | null = null
  let next: ReturnType<typeof setTimeout> | undefined

  function halt(): void {
    clearTimeout(next)
    stop?.abort()
    stop = null
  }

  async function ask(id: string, asking: AbortController): Promise<void> {
    try {
      const found = dataOf(await api.GET('/api/v1/jobs/{jobId}/view', { params: { path: { jobId: id } }, signal: asking.signal }))
      if (asking.signal.aborted) return
      view.value = found.view
      error.value = null
    } catch (failure) {
      if (asking.signal.aborted) return
      error.value = failure instanceof Error ? failure.message : String(failure)
    }
    if (!asking.signal.aborted) next = setTimeout(() => void ask(id, asking), JOB_VIEW_MS)
  }

  watch(jobId, () => {
    view.value = null
    error.value = null
  })

  watch(
    [jobId, active, visibility],
    ([id, on, seen]) => {
      halt()
      if (!on) view.value = null
      if (!id || !on || seen === 'hidden') return
      stop = new AbortController()
      void ask(id, stop)
    },
    { immediate: true },
  )

  onScopeDispose(halt)

  return { view, error }
}
