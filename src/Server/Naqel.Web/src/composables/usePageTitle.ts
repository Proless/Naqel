import { useTitle } from '@vueuse/core'
import { computed } from 'vue'
import { useI18n } from 'vue-i18n'
import { useRoute } from 'vue-router'
import { usePlugins } from '../stores/plugins'
import { useTransfers } from '../stores/transfers'

/**
 * The page's title: "Transfers – Naqel", or with the page it belongs to, "Appearance – Settings – Naqel"; and while
 * transfers run, how many and how far: "(2) Naqel – 43%".
 */
export function usePageTitle() {
  const route = useRoute()
  const transfers = useTransfers()
  const plugins = usePlugins()
  const { t } = useI18n()
  // What isn't named by the catalog: a plugin's page, a plugin's settings and a location's files
  const named = computed(() => {
    const { pluginId, page, name } = route.params
    switch (route.name) {
      case 'plugin-page':
        return plugins.pages.find((each) => each.pluginId === pluginId && each.key === page)?.title
      case 'plugin-settings':
        return plugins.all.find((each) => each.id === pluginId)?.name
      case 'location-files':
        return String(name)
      default:
        return undefined
    }
  })
  const title = computed(() => {
    const now = transfers.activity
    if (now.running > 0) {
      return now.percent === null
        ? t('title.running', { running: now.running })
        : t('title.runningShare', { running: now.running, share: Math.floor(now.percent) / 100 })
    }
    const page = named.value ?? (route.meta.title ? t(route.meta.title) : null)
    const parent = route.meta.parent
    if (!page) return t('app.name')
    return parent ? t('title.page', { page, section: t(parent.title) }) : t('title.section', { section: page })
  })
  useTitle(title)
}
