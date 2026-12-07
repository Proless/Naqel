import { useTitle } from '@vueuse/core'
import { computed } from 'vue'
import { useRoute } from 'vue-router'
import { useDownloads } from '../stores/downloads'
import { useEngines } from '../stores/engines'

/** The page's title: the section, and while transfers run, how many and how far: "(2) Naqel – 43%". */
export function usePageTitle() {
  const route = useRoute()
  const downloads = useDownloads()
  const engines = useEngines()
  const title = computed(() => {
    const now = downloads.activity
    if (now.running > 0) {
      return `(${now.running}) Naqel${now.percent === null ? '' : ` – ${Math.floor(now.percent)}%`}`
    }
    // An engine's page is called as the engine is
    const engine = typeof route.params.engine === 'string' ? engines.titleOf(route.params.engine) : null
    const section = engine ?? (typeof route.meta.title === 'string' ? route.meta.title : null)
    return section ? `${section} – Naqel` : 'Naqel'
  })
  useTitle(title)
}
