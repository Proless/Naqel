import { computed } from 'vue'
import type { NavGroup } from '../lib/nav'
import { engineIcon } from '../lib/facts'
import { matches } from '../lib/jobs'
import { useEngines } from '../stores/engines'
import { useServer } from '../stores/server'
import { useTransfers } from '../stores/transfers'

/**
 * The side bar's sections, in groups (9d): the transfers, with a page for each engine below them (ADR-0024), and
 * managing the places they use, the plugins, the accounts and, on a server, who may use it; and at its foot the
 * settings and what Naqel is. Counts are the transfers under way.
 */
export function useSections() {
  const server = useServer()
  const transfers = useTransfers()
  const engines = useEngines()
  void engines.load().catch(() => undefined)

  const sections = computed<NavGroup[]>(() => [
    {
      label: 'Main',
      items: [
        {
          label: 'Transfers',
          icon: 'i-lucide-arrow-down-up',
          to: '/transfers',
          exact: true,
          count: transfers.counts.active,
          busy: transfers.activity.transferring,
          children: engines.all.map((engine) => ({
            label: engine.title,
            icon: engineIcon(engine.name),
            to: `/transfers/${engine.name}`,
            count: transfers.all.filter((job) => job.engine === engine.name && matches('active', job.state)).length,
          })),
        },
      ],
    },
    {
      label: 'Management',
      items: [
        { label: 'Locations', icon: 'i-lucide-folder', to: '/locations' },
        { label: 'Plugins', icon: 'i-lucide-puzzle', to: '/plugins' },
        { label: 'Accounts', icon: 'i-lucide-user', to: '/accounts' },
        // The desktop's window has no password or keys
        ...(server.access?.desktop ? [] : [{ label: 'Access', icon: 'i-lucide-shield', to: '/access' }]),
      ],
    },
  ])

  const more: NavGroup[] = [
    {
      items: [
        { label: 'Settings', icon: 'i-lucide-settings', to: '/settings' },
        { label: 'About', icon: 'i-lucide-info', to: '/about' },
      ],
    },
  ]

  return { sections, more }
}
