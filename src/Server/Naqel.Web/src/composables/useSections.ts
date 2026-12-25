import { computed } from 'vue'
import { useI18n } from 'vue-i18n'
import { isDone } from '../lib/format'
import { usePlugins } from '../stores/plugins'
import { useTransfers } from '../stores/transfers'

/** A section of the UI: where it goes, and how many of what it holds aren't completed. */
export interface Section {
  label: string
  icon: string
  to: string
  count?: number
}

/**
 * What the side bar and a phone's bar lead to: the transfers, with how many aren't completed, and the plugins' pages, such as
 * yt-dlp's search; and the settings. The locations are between them, each its own way.
 */
export function useSections() {
  const transfers = useTransfers()
  const plugins = usePlugins()
  const { t } = useI18n()

  const sections = computed<Section[]>(() => [
    { label: t('nav.transfers'), icon: 'i-lucide-arrow-down-up', to: '/transfers', count: transfers.all.filter((job) => !isDone(job.state)).length || undefined },
    ...plugins.pages.map((page) => ({ label: page.title, icon: page.icon, to: page.to })),
  ])
  const settings = computed<Section>(() => ({ label: t('nav.settings'), icon: 'i-lucide-settings', to: '/settings' }))

  return { sections, settings }
}
