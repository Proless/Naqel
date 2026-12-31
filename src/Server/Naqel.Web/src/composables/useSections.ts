import { computed, ref } from 'vue'
import { useI18n } from 'vue-i18n'
import { useRouter } from 'vue-router'
import { bytes, isDone } from '../lib/format'
import { missingText, spaceTaken } from '../lib/locations'
import { useLocations } from '../stores/locations'
import { usePlugins } from '../stores/plugins'
import { useTransfers } from '../stores/transfers'

/** Something on a section's page with a page of its own, such as a location: a line below the section in the side bar. */
export interface SectionItem {
  label: string
  to: string
  /** What there is to say of it, such as its free space. */
  note?: string | null
  /** How full it is, from 0 to 100, as a bar. */
  taken?: number | null
}

/** A section of the UI: where it goes, how many of what it holds aren't completed, and what's on its page. */
export interface Section {
  label: string
  icon: string
  to: string
  count?: number
  /** What the side bar lists below it, each with a page of its own. */
  items?: SectionItem[]
  /** A button beside it for one more of them. */
  add?: { label: string; disabled: boolean; run: () => void }
  /** It gives way on a phone, whose bar has room for five, to the others. */
  givesWay?: boolean
}

/**
 * What the side bar and a phone's bar lead to: the transfers, with how many aren't completed, the plugins' pages, such as
 * Real-Debrid's of the account, and the locations, with each of them; and at the foot the settings and About, which a phone has in the
 * settings' menu. Whatever has things with pages of their own is a section with `items`.
 */
export function useSections() {
  const store = useTransfers()
  const plugins = usePlugins()
  const locations = useLocations()
  const router = useRouter()
  const { t } = useI18n()
  /** Whether the dialog for a new location is open. */
  const addingLocation = ref(false)

  const sections = computed<Section[]>(() => [
    { label: t('nav.transfers'), icon: 'i-lucide-arrow-down-up', to: '/transfers', count: store.all.filter((transfer) => !isDone(transfer.state)).length || undefined },
    ...plugins.pages.map((page) => ({ label: page.title, icon: page.icon, to: page.to, givesWay: true })),
    {
      label: t('nav.locations'),
      icon: 'i-lucide-hard-drive',
      to: '/locations',
      items: locations.all.map((location) => {
        const details = locations.details[location.name]
        const free = details?.available == null ? null : t('locations.space.free', { free: bytes(details.available) })
        return {
          label: location.title,
          to: router.resolve({ name: 'location-files', params: { name: location.name } }).path,
          note: location.available ? (missingText(details)?.badge ?? free) : t('locations.unavailable'),
          taken: location.available ? spaceTaken(details) : null,
        }
      }),
      add: { label: t('locations.new'), disabled: !locations.loaded, run: () => (addingLocation.value = true) },
    },
  ])
  const settings = computed<Section>(() => ({ label: t('nav.settings'), icon: 'i-lucide-settings', to: '/settings' }))
  const about = computed<Section>(() => ({ label: t('nav.about'), icon: 'i-lucide-info', to: '/about' }))

  return { sections, settings, about, addingLocation }
}
