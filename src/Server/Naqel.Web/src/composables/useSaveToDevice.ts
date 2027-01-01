import { useToast } from '@nuxt/ui/composables'
import { computed } from 'vue'
import { useRouter } from 'vue-router'
import { serverMessage } from '../api/client'
import { host, hostAvailable } from '../api/host'
import { t } from '../i18n'
import { messageOf } from '../lib/errors'
import type { LocationItem } from '../lib/locations'
import { useDesktop } from '../stores/desktop'
import { useLocations } from '../stores/locations'
import { useServer } from '../stores/server'
import { useTransfers } from '../stores/transfers'

type ToastAction = { label: string; onClick: () => void }
type Saved = Pick<LocationItem, 'name' | 'path' | 'isFolder' | 'uri'>

/**
 * Saves files and folders of a location on the user's device, whatever shows the page: a browser downloads them, several or a folder
 * as a ZIP file; the desktop app has no downloads, but asks for a folder of its computer and saves them there as transfers of its own,
 * each as it is, also from a server whose page its window shows. An app with only servers has no transfers to show, and saves them itself.
 */
export function useSaveToDevice() {
  const server = useServer()
  const desktop = useDesktop()
  const locations = useLocations()
  const store = useTransfers()
  const router = useRouter()
  const toast = useToast()

  /** Whether it's offered: in the app's own page, once the app has answered. */
  const available = computed(() => !server.access?.desktop || desktop.available)

  // Why each can't be saved, or null for one that's on its way, and what shows those; none when the user picked no folder
  async function onComputer(location: string, items: readonly Saved[]): Promise<{ errors: (string | null)[]; show?: ToastAction } | null> {
    if (!server.access?.desktop) {
      const answer = await host.saveToDevice(location, items.map(({ path, isFolder }) => ({ path, isFolder })))
      return (
        answer && {
          errors: answer.errors.map((error) => error && serverMessage(error.key, error.arguments, error.message)),
          show: answer.showsTransfers ? { label: t('files.showOnComputer'), onClick: () => void host.showTransfers().catch(() => undefined) } : undefined,
        }
      )
    }
    const folder = await desktop.pickFolder(t('files.saveTitle', { count: items.length, name: items[0]!.name }))
    if (!folder) return null
    const added = await store.addAll(items.map((item) => ({ source: item.uri, destination: folder.uri, folder: item.isFolder ? item.name : undefined, resolver: 'naqel' })))
    return { errors: added.map(({ error }) => error ?? null), show: { label: t('files.showTransfers'), onClick: () => void router.push('/transfers') } }
  }

  /** Saves them, and says so, or why one can't be; whether any is on its way. */
  async function save(location: string, items: readonly Saved[]): Promise<boolean> {
    const failed = (item: Saved, why: string) => toast.add({ color: 'error', icon: 'i-lucide-circle-x', title: t('files.notSaved', { name: item.name }), description: why })
    try {
      if (!server.access?.desktop && !hostAvailable()) {
        await locations.saveToDevice(location, items.map(({ path }) => path))
        return true
      }
      const answer = await onComputer(location, items)
      if (!answer) return false
      const { errors, show } = answer
      errors.forEach((error, i) => error && failed(items[i]!, error))
      const saving = items.filter((_, i) => !errors[i])
      if (saving.length === 0) return false
      toast.add({
        color: 'success',
        icon: 'i-lucide-download',
        title: t('files.saving', { count: saving.length, name: saving[0]!.name }),
        actions: show && [{ ...show, color: 'neutral', variant: 'outline' }],
      })
      return true
    } catch (error) {
      failed(items[0]!, messageOf(error))
      return false
    }
  }

  return { available, save }
}
