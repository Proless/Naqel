import { useToast } from '@nuxt/ui/composables'
import { computed, inject, provide, ref, watch, type InjectionKey } from 'vue'
import { useI18n } from 'vue-i18n'
import type { JobInfo } from '../api/client'
import { canPause, canResume } from '../lib/actions'
import { copyText } from '../lib/clipboard'
import { messageOf } from '../lib/errors'
import { needsSignIn } from '../lib/jobs'
import { useAccounts } from '../stores/accounts'
import { usePrompts } from '../stores/prompts'
import { useTransfers } from '../stores/transfers'
import { useSignIn } from './useSignIn'

/**
 * What can be done with transfers, one or several, the same for a row, a group and a transfer's details: their changes show when
 * their events come, and why one failed in a toast. With it goes what's open for them: the details, and the question before
 * removing. The page provides it; its rows and panels use it.
 */
function makeTransferActions() {
  const transfers = useTransfers()
  const prompts = usePrompts()
  const accounts = useAccounts()
  const { signIn: signInTo, serviceFor } = useSignIn()
  const toast = useToast()
  const { t } = useI18n()

  async function attempt(what: 'pause' | 'resume' | 'remove' | 'copy', task: () => Promise<unknown>): Promise<void> {
    try {
      await task()
    } catch (error) {
      toast.add({ color: 'error', icon: 'i-lucide-circle-x', title: t(`transfers.failed.${what}`), description: messageOf(error) })
    }
  }
  const pauseEach = (jobs: readonly JobInfo[]) => Promise.all(jobs.filter((job) => canPause(job.state)).map((job) => transfers.pause(job.id)))
  // One that waits to be tried again is tried now
  const resume = (jobs: readonly JobInfo[]) =>
    attempt('resume', () => Promise.all(jobs.filter((job) => canResume(job.state) || job.waitsUntil).map((job) => transfers.resume(job.id))))

  // Details, of the transfer as it is now; they close with it
  const shownId = ref<string | null>(null)
  const shown = computed(() => (shownId.value ? (transfers.get(shownId.value) ?? null) : null))
  watch(shown, (job) => {
    if (!job) shownId.value = null
  })

  const removing = ref<{ jobs: readonly JobInfo[]; deleteData: boolean }>({ jobs: [], deleteData: false })
  const removeOpen = ref(false)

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
    pause: (jobs: readonly JobInfo[]) => attempt('pause', () => pauseEach(jobs)),
    /** Pauses what waits first, so none of it starts in the place of one that's paused. */
    pauseAll: (running: readonly JobInfo[], queued: readonly JobInfo[]) =>
      attempt('pause', async () => {
        await pauseEach(queued)
        await pauseEach(running)
      }),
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
    copy: (job: JobInfo) =>
      attempt('copy', async () => {
        await copyText(job.reference)
        toast.add({ color: 'success', icon: 'i-lucide-copy', title: t('transfers.linkCopied') })
      }),
    removing,
    removeOpen,
    askRemove(jobs: readonly JobInfo[], deleteData = false): void {
      removing.value = { jobs, deleteData }
      removeOpen.value = true
    },
    async remove(deleteData: boolean): Promise<void> {
      removeOpen.value = false
      await attempt('remove', () => Promise.all(removing.value.jobs.map((job) => transfers.remove(job.id, deleteData))))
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
