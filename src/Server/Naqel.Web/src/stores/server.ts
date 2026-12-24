import { defineStore } from 'pinia'
import { t } from '../i18n'
import { computed, ref } from 'vue'
import { api, dataOf, onUnauthorized, type AccessInfo, type NaqelInfo } from '../api/client'
import { followEvents, type EventsStatus } from '../api/events'
import { useTransfers } from './transfers'
import { useLocations } from './locations'
import { usePlugins } from './plugins'
import { useAccounts } from './accounts'
import { useEngines } from './engines'
import { useResolvers } from './resolvers'
import { usePluginMessages } from './pluginMessages'
import { useSettings } from './settings'
import { useQuestions } from './questions'
import { useToast } from '@nuxt/ui/composables'
import { jobName } from '../lib/format'
import type { Router } from 'vue-router'
import { translatePluginMessage } from '../i18n/plugins'

/**
 * The server as the whole UI sees it: who may use it, which Naqel it is, where transfers go by default, and whether
 * its events come through. It follows the events for the transfers' store, and announces jobs that end.
 */
export const useServer = defineStore('server', () => {
  const access = ref<AccessInfo | null>(null)
  const info = ref<NaqelInfo | null>(null)
  const status = ref<EventsStatus>('connecting')
  const settings = useSettings()
  const defaultDestination = computed(() => settings.current?.defaultDestination ?? null)
  let router: Router | undefined
  let stopFollowing: (() => void) | undefined

  async function refreshAccess(): Promise<void> {
    access.value = dataOf(await api.GET('/api/v1/auth'))
    settings.takeUi(access.value.ui)
  }

  function follow(): void {
    const transfers = useTransfers()
    const questions = useQuestions()
    // The other sections list what they show when they're first opened, and again when it changes
    const sections = [useLocations(), usePlugins(), useAccounts(), useEngines(), useResolvers(), usePluginMessages()]
    const toast = useToast()
    stopFollowing?.()
    stopFollowing = followEvents({
      onEvent(event) {
        questions.take(event)
        sections.forEach((section) => section.take(event))
        const ended = transfers.take(event)
        if (ended && router) {
          const name = jobName(ended.job)
          const go = router
          // A failure stays until it's dismissed; a completed transfer goes after a few seconds
          toast.add(
            ended.failed
              ? {
                  color: 'error',
                  icon: 'i-lucide-circle-x',
                  title: t('transfers.toast.failed', { name }),
                  description: ended.job.error
                    ? translatePluginMessage(useEngines().pluginOf(ended.job.engine), ended.job.error.key, ended.job.error.message, ended.job.error.arguments)
                    : undefined,
                  duration: Infinity,
                  progress: false,
                  actions: [{ label: t('transfers.toast.show'), variant: 'link', onClick: () => void go.push('/transfers?state=failed') }],
                }
              : {
                  color: 'success',
                  icon: 'i-lucide-circle-check',
                  title: t('transfers.toast.completed', { name }),
                  actions: [{ label: t('transfers.toast.show'), variant: 'link', onClick: () => void go.push('/transfers?state=completed') }],
                },
          )
        }
        settings.take(event)
      },
      load: async () => {
        const [jobs, waiting] = await Promise.all([api.GET('/api/v1/jobs'), api.GET('/api/v1/interactions'), settings.load()])
        transfers.reset(dataOf(jobs))
        questions.reset(dataOf(waiting))
        // What the other sections show may have changed while the connection was lost
        sections.forEach((section) => section.take(null))
      },
      onStatus: (value) => (status.value = value),
      onUnauthorized: () => void signedOut(),
    })
  }

  async function signedOut(): Promise<void> {
    stopFollowing?.()
    stopFollowing = undefined
    await refreshAccess().catch(() => undefined)
    const current = router?.currentRoute.value
    if (router && current && current.name !== 'sign-in') {
      await router.push({ name: 'sign-in', query: { next: current.fullPath } })
    }
  }

  // A request turned away, such as after the password changed elsewhere, ends this sign-in
  onUnauthorized(() => void signedOut())

  return {
    access,
    info,
    status,
    defaultDestination,
    async start(app: Router) {
      router = app
      await refreshAccess()
      info.value = dataOf(await api.GET('/api/info'))
      if (access.value?.allowed) {
        follow()
      }
    },
    async signIn(password: string) {
      await api.POST('/api/v1/auth/sign-in', { body: { password } })
      await refreshAccess()
      follow()
    },
    async signOut() {
      await api.POST('/api/v1/auth/sign-out')
      await signedOut()
    },
    /** Gives the server a password, or a new one, or with null none; this browser stays signed in with a new one. */
    async setPassword(password: string | null, currentPassword: string | null = null) {
      await api.PUT('/api/v1/auth/password', { body: { password, currentPassword } })
      await refreshAccess()
    },
  }
})
