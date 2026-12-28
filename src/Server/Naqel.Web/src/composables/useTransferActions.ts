import { useToast } from '@nuxt/ui/composables'
import { computed, inject, provide, ref, watch, type InjectionKey } from 'vue'
import { useI18n } from 'vue-i18n'
import type { JobInfo } from '../api/client'
import { canContinue, canPause } from '../lib/actions'
import { copyText } from '../lib/clipboard'
import { deviceIdOf, entriesOfFiles, pickFiles } from '../lib/device-files'
import { messageOf } from '../lib/errors'
import { jobName } from '../lib/format'
import { needsSignIn } from '../lib/jobs'
import { linksOf, type LinkGroup } from '../lib/links'
import { useAccounts } from '../stores/accounts'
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
  const transfers = useTransfers()
  const prompts = usePrompts()
  const accounts = useAccounts()
  const deviceFiles = useDeviceFiles()
  const { signIn: signInTo, serviceFor } = useSignIn()
  const toast = useToast()
  const { t } = useI18n()

  const failed = (title: string, description: string) => toast.add({ color: 'error', icon: 'i-lucide-circle-x', title, description })

  // Does something with transfers in one step, which says of each that it couldn't be done with why: one toast has how many,
  // and each reason once
  async function act(what: 'pause' | 'resume' | 'remove', jobs: readonly JobInfo[], task: (ids: string[]) => Promise<string[]>): Promise<void> {
    if (jobs.length === 0) return
    try {
      const reasons = await task(jobs.map((job) => job.id))
      if (reasons.length > 0) failed(t(`transfers.failed.${what}`, { count: reasons.length }), [...new Set(reasons)].slice(0, 3).join('\n'))
    } catch (error) {
      failed(t(`transfers.failed.${what}`, { count: jobs.length }), messageOf(error))
    }
  }
  const resume = (jobs: readonly JobInfo[]) => act('resume', jobs.filter(canContinue), transfers.resume)

  // Details, of the transfer as it is now; they close with it
  const shownId = ref<string | null>(null)
  const shown = computed(() => (shownId.value ? (transfers.get(shownId.value) ?? null) : null))
  watch(shown, (job) => {
    if (!job) shownId.value = null
  })

  const removing = ref<{ jobs: readonly JobInfo[]; deleteData: boolean }>({ jobs: [], deleteData: false })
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

  // One that failed for want of an account goes on once it's signed in to; the services say which has one
  watch(
    () => transfers.all.some(needsSignIn),
    (some) => {
      if (some && !accounts.loaded) void accounts.load().catch(() => undefined)
    },
    { immediate: true },
  )

  return {
    shown,
    open: (id: string): void => void (shownId.value = id),
    close: (): void => void (shownId.value = null),
    /** Pauses those that can be; none of them starts in the place of another that ran. */
    pause: (jobs: readonly JobInfo[]) => act('pause', jobs.filter((job) => canPause(job.state)), transfers.pause),
    resume,
    /** Opens the prompt a transfer waits for a response to. */
    respond(job: JobInfo): void {
      const prompt = prompts.forJob(job.id)
      if (prompt) prompts.show(prompt.id)
    },
    /** The service whose account a transfer needs, or null. */
    serviceFor,
    /** Signs in to the service transfers need an account at, the same for all, and tries them again. */
    async signIn(jobs: readonly JobInfo[]): Promise<void> {
      const service = jobs[0] ? serviceFor(jobs[0]) : null
      if (service && (await signInTo(service, jobs[0]!.reference))) await resume(jobs)
    },
    /** Has the files of a transfer from this device chosen again, as the page that had them was closed, and goes on with it. */
    async chooseAgain(job: JobInfo): Promise<void> {
      const isFolder = job.reference.endsWith('/')
      const files = await pickFiles(isFolder, false)
      if (files.length === 0) return
      try {
        if (!(await deviceFiles.goOn(deviceIdOf(job.reference)!, entriesOfFiles(files)[0]))) {
          failed(isFolder ? t('transfers.failed.otherFolder') : t('transfers.failed.otherFile'), t('transfers.failed.otherHelp', { name: jobName(job) }))
        }
      } catch (error) {
        failed(t('transfers.failed.resume', { count: 1 }), messageOf(error))
      }
    },
    /** Copies a transfer's link, or, where its files come from others too, shows them all to choose from. */
    async copyLink(job: JobInfo): Promise<void> {
      try {
        links.value = linksOf(job.reference, await transfers.linksOf(job.id))
      } catch (error) {
        failed(t('transfers.failed.copy'), messageOf(error))
        return
      }
      if (links.value.length > 1 || links.value[0]!.links.length > 1) linksOpen.value = true
      // A browser may refuse, as asking for the links came between the click and this; the dialog's button is a click of its own
      else await putOnClipboard([job.reference]).catch(() => (linksOpen.value = true))
    },
    copy,
    links,
    linksOpen,
    removing,
    removeOpen,
    askRemove(jobs: readonly JobInfo[], deleteData = false): void {
      removing.value = { jobs, deleteData }
      removeOpen.value = true
    },
    async remove(deleteData: boolean): Promise<void> {
      removeOpen.value = false
      await act('remove', removing.value.jobs, (ids) => transfers.remove(ids, deleteData))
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
