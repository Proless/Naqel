import { useTitle } from '@vueuse/core'
import { computed } from 'vue'
import { useI18n } from 'vue-i18n'
import { useRoute } from 'vue-router'
import { usePlugins } from '../stores/plugins'
import { useTransfers } from '../stores/transfers'

/**
 * The page's title: the section, or a plugin's page as its plugin calls it, and while transfers run, how many and how
 * far: "(2) Naqel – 43%".
 */
export function usePageTitle() {
  const route = useRoute()
  const transfers = useTransfers()
  const plugins = usePlugins()
  const { t } = useI18n()
  const title = computed(() => {
    const now = transfers.activity
    if (now.running > 0) {
      return now.percent === null
        ? t('title.running', { running: now.running })
        : t('title.runningShare', { running: now.running, share: Math.floor(now.percent) / 100 })
    }
    const section =
      route.name === 'plugin-page'
        ? (plugins.pages.find((page) => page.pluginId === route.params.pluginId && page.key === route.params.page)?.title ?? null)
        : typeof route.meta.title === 'string'
          ? t(route.meta.title)
          : null
    return section ? t('title.section', { section }) : t('app.name')
  })
  useTitle(title)
}
