import { useToast } from '@nuxt/ui/composables'
import { watch } from 'vue'
import { useRouter } from 'vue-router'
import type { TransferInfo } from '../api/client'
import { t } from '../i18n'
import { translatePluginMessage } from '../i18n/plugins'
import { transferName } from '../lib/format'
import { useEnded, type Ending } from '../stores/ended'
import { useEngines } from '../stores/engines'
import { dialogOpen } from './useOpenDialogs'

/** How long the notice of completed transfers stays; the one of failed transfers stays until it's dismissed. */
export const COMPLETED_MS = 5000

/**
 * Tells the user about transfers that end, in one notice for those that failed and one for those that completed, which
 * counts them where there are several. While a dialog is open they wait, so they never lie over its buttons.
 */
export function useEndedNotices(): void {
  const ended = useEnded()
  const engines = useEngines()
  const toast = useToast()
  const router = useRouter()

  /** Why they failed, where it's the same for all of them. */
  function reasonOf(transfers: TransferInfo[]): string | undefined {
    const reasons = new Set(
      transfers.map(({ engine, error }) => (error ? translatePluginMessage(engines.pluginOf(engine), error.key, error.message, error.arguments) : undefined)),
    )
    return reasons.size === 1 ? [...reasons][0] : undefined
  }

  function follow(ending: Ending): void {
    // The notice on screen: its id, another for each, as one that's closing can't be opened again, and how many it says
    let shown: { id: string; count: number } | null = null
    let made = 0

    watch(
      [() => ended[ending], dialogOpen],
      ([transfers, waits]) => {
        if (shown && (waits || transfers.length === 0)) {
          toast.remove(shown.id)
          shown = null
          // Completed ones were heard about by now; failed ones come back once the dialog is closed
          if (ending === 'completed') ended.heard('completed')
          return
        }
        if (waits || transfers.length === 0) return
        const more = !shown || transfers.length > shown.count
        shown = { id: shown?.id ?? `${ending}-${++made}`, count: transfers.length }
        const { id } = shown
        const notice = {
          title: t(`transfers.toast.${ending}`, { count: transfers.length, name: transferName(transfers[0]!) }),
          description: ending === 'failed' ? reasonOf(transfers) : undefined,
          // A millisecond more or less starts the time anew when another completed
          duration: ending === 'failed' ? Infinity : COMPLETED_MS + (transfers.length % 2),
        }
        if (!more) return toast.update(id, notice)
        toast.add({
          id,
          color: ending === 'failed' ? 'error' : 'success',
          icon: ending === 'failed' ? 'i-lucide-circle-x' : 'i-lucide-circle-check',
          progress: ending === 'completed',
          actions: [{ label: t('transfers.toast.show'), variant: 'link', onClick: () => void router.push(`/transfers?group=${ending === 'failed' ? 'attention' : 'completed'}`) }],
          'onUpdate:open': (open: boolean) => {
            if (open || shown?.id !== id) return
            shown = null
            ended.heard(ending)
          },
          ...notice,
        })
      },
      { immediate: true },
    )
  }

  follow('failed')
  follow('completed')
}
