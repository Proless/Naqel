import { useToast } from '@nuxt/ui/composables'
import { computed, inject, provide, ref, watch, type InjectionKey } from 'vue'
import { useI18n } from 'vue-i18n'
import type { TransferInfo } from '../api/client'
import { canContinue, canPause } from '../lib/actions'
import { copyText } from '../lib/clipboard'
import { deviceIdOf, entriesOfFiles, pickFiles } from '../lib/device-files'
import { messageOf } from '../lib/errors'
import { transferName } from '../lib/format'
import { signInLink } from '../lib/transfers'
import { linksOf, type LinkGroup } from '../lib/links'
import { useDeviceFiles } from '../stores/device-files'
import { usePrompts } from '../stores/prompts'
import { useTransfers } from '../stores/transfers'
import { useSignIn } from './useSignIn'

/**
 * What can be done with transfers, one or several, the same for a row, a group and a transfer's details: their changes show when
 * their events come, and why one failed in a toast. With it goes what's open for them: the details, the question before
 * removing, and a transfer's links. The page provides it; its rows and panels use it.
 */
function makeTransferActions() {
  const store = useTransfers()
  const prompts = usePrompts()
  const deviceFiles = useDeviceFiles()
  const { signIn: signInTo, serviceFor } = useSignIn()
  const toast = useToast()
  const { t } = useI18n()

  const failed = (title: string, description: string) => toast.add({ color: 'error', icon: 'i-lucide-circle-x', title, description })

  // Does something with transfers in one step, which says of each that it couldn't be done with why: one toast has how many,
  // and each reason once
  async function act(what: 'pause' | 'resume' | 'remove', transfers: readonly TransferInfo[], task: (ids: string[]) => Promise<string[]>): Promise<void> {
    if (transfers.length === 0) return
    try {
      const reasons = await task(transfers.map((transfer) => transfer.id))
      if (reasons.length > 0) failed(t(`transfers.failed.${what}`, { count: reasons.length }), [...new Set(reasons)].slice(0, 3).join('\n'))
    } catch (error) {
      failed(t(`transfers.failed.${what}`, { count: transfers.length }), messageOf(error))
    }
  }
  const resume = (transfers: readonly TransferInfo[]) => act('resume', transfers.filter(canContinue), store.resume)

  // Details, of the transfer as it is now; they close with it
  const shownId = ref<string | null>(null)
  const shown = computed(() => (shownId.value ? (store.get(shownId.value) ?? null) : null))
  watch(shown, (transfer) => {
    if (!transfer) shownId.value = null
  })

  const removing = ref<{ transfers: readonly TransferInfo[]; deleteData: boolean }>({ transfers: [], deleteData: false })
  const removeOpen = ref(false)

  const links = ref<LinkGroup[]>([])
  const linksOpen = ref(false)
  async function putOnClipboard(chosen: readonly string[]): Promise<void> {
    await copyText(chosen.join('\n'))
    toast.add({ color: 'success', icon: 'i-lucide-copy', title: t('transfers.linkCopied', { count: chosen.length }) })
  }
  async function copy(chosen: readonly string[]): Promise<void> {
    try {
      await putOnClipboard(chosen)
    } catch (error) {
      failed(t('transfers.failed.copy'), messageOf(error))
    }
  }

  return {
    shown,
    open: (id: string): void => void (shownId.value = id),
    close: (): void => void (shownId.value = null),
    /** Pauses those that can be; none of them starts in the place of another that ran. */
    pause: (transfers: readonly TransferInfo[]) => act('pause', transfers.filter((transfer) => canPause(transfer.state)), store.pause),
    resume,
    /** Opens the prompt a transfer waits for a response to. */
    respond(transfer: TransferInfo): void {
      const prompt = prompts.forTransfer(transfer.id)
      if (prompt) prompts.show(prompt.id)
    },
    /** The service whose account a transfer needs, or null. */
    serviceFor,
    /** Signs in to the service transfers need an account at, the same for all, and tries them again. */
    async signIn(transfers: readonly TransferInfo[]): Promise<void> {
      const service = transfers[0] ? serviceFor(transfers[0]) : null
      if (service && (await signInTo(service, signInLink(transfers[0]!)))) await resume(transfers)
    },
    /** Has the files of a transfer from this device chosen again, as the page that had them was closed, and goes on with it. */
    async chooseAgain(transfer: TransferInfo): Promise<void> {
      const isFolder = transfer.reference.endsWith('/')
      const files = await pickFiles(isFolder, false)
      if (files.length === 0) return
      try {
        if (!(await deviceFiles.goOn(deviceIdOf(transfer.reference)!, entriesOfFiles(files)[0]))) {
          failed(isFolder ? t('transfers.failed.otherFolder') : t('transfers.failed.otherFile'), t('transfers.failed.otherHelp', { name: transferName(transfer) }))
        }
      } catch (error) {
        failed(t('transfers.failed.resume', { count: 1 }), messageOf(error))
      }
    },
    /** Copies a transfer's link, or, where its files come from others too, shows them all to choose from. */
    async copyLink(transfer: TransferInfo): Promise<void> {
      try {
        links.value = linksOf(transfer.reference, await store.linksOf(transfer.id))
      } catch (error) {
        failed(t('transfers.failed.copy'), messageOf(error))
        return
      }
      if (links.value.length > 1 || links.value[0]!.links.length > 1) linksOpen.value = true
      // A browser may refuse, as asking for the links came between the click and this; the dialog's button is a click of its own
      else await putOnClipboard([transfer.reference]).catch(() => (linksOpen.value = true))
    },
    copy,
    links,
    linksOpen,
    removing,
    removeOpen,
    askRemove(transfers: readonly TransferInfo[], deleteData = false): void {
      removing.value = { transfers, deleteData }
      removeOpen.value = true
    },
    async remove(deleteData: boolean): Promise<void> {
      removeOpen.value = false
      await act('remove', removing.value.transfers, (ids) => store.remove(ids, deleteData))
    },
  }
}

export type TransferActions = ReturnType<typeof makeTransferActions>
const key: InjectionKey<TransferActions> = Symbol('transfer actions')

export function provideTransferActions(): TransferActions {
  const actions = makeTransferActions()
  provide(key, actions)
  return actions
}

export function useTransferActions(): TransferActions {
  const actions = inject(key)
  if (!actions) throw new Error('useTransferActions is for what is on the transfers page, which provides them')
  return actions
}
