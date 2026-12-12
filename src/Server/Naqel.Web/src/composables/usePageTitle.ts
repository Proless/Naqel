import { useTitle } from '@vueuse/core'
import { computed } from 'vue'
import { useI18n } from 'vue-i18n'
import { useRoute } from 'vue-router'
import { useTransfers } from '../stores/transfers'
import { useEngines } from '../stores/engines'

/** The page's title: the section, and while transfers run, how many and how far: "(2) Naqel – 43%". */
export function usePageTitle() {
  const route = useRoute()
  const transfers = useTransfers()
  const engines = useEngines()
  const { t } = useI18n()
  const title = computed(() => {
    const now = transfers.activity
    if (now.running > 0) {
      return now.percent === null
        ? t('title.running', { running: now.running })
        : t('title.runningShare', { running: now.running, share: Math.floor(now.percent) / 100 })
    }
    // An engine's page is called as the engine is
    const engine = typeof route.params.engine === 'string' ? engines.titleOf(route.params.engine) : null
    const section = engine ?? (typeof route.meta.title === 'string' ? t(route.meta.title) : null)
    return section ? t('title.section', { section }) : t('app.name')
  })
  useTitle(title)
}
