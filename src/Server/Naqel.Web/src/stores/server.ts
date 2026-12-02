import { defineStore } from 'pinia'
import { ref } from 'vue'
import { api, dataOf, onUnauthorized, type AccessInfo, type NaqelInfo } from '../api/client'
import { followEvents, type EventsStatus } from '../api/events'
import { useDownloads } from './downloads'
import { useLocations } from './locations'
import { usePlugins } from './plugins'
import { useAccounts } from './accounts'
import { useQuestions } from './questions'
import { useToast } from '@nuxt/ui/composables'
import { jobName } from '../lib/format'
import type { Router } from 'vue-router'

/**
 * The server as the whole UI sees it: who may use it, which Naqel it is, where downloads go by default, and whether
 * its events come through. It follows the events for the downloads store, and announces jobs that end.
 */
export const useServer = defineStore('server', () => {
  const access = ref<AccessInfo | null>(null)
  const info = ref<NaqelInfo | null>(null)
  const status = ref<EventsStatus>('connecting')
  const defaultDestination = ref<string | null>(null)
  let router: Router | undefined
  let stopFollowing: (() => void) | undefined

  async function refreshAccess(): Promise<void> {
    access.value = dataOf(await api.GET('/api/v1/auth'))
  }

  async function loadSettings(): Promise<void> {
    defaultDestination.value = dataOf(await api.GET('/api/v1/settings')).defaultDestination
  }

  function follow(): void {
    const downloads = useDownloads()
    const questions = useQuestions()
    // The other sections list what they show when they're first opened, and again when it changes
    const sections = [useLocations(), usePlugins(), useAccounts()]
    const toast = useToast()
    stopFollowing?.()
    stopFollowing = followEvents({
      onEvent(event) {
        questions.take(event)
        sections.forEach((section) => section.take(event))
        const ended = downloads.take(event)
        if (ended && router) {
          const name = jobName(ended.job)
          const go = router
          // A failure stays until it's dismissed; a finished download goes after a few seconds
          toast.add(
            ended.failed
              ? {
                  color: 'error',
                  icon: 'i-lucide-circle-x',
                  title: `${name} failed`,
                  description: ended.job.error?.message,
                  duration: Infinity,
                  progress: false,
                  actions: [{ label: 'Show', variant: 'link', onClick: () => void go.push('/downloads/failed') }],
                }
              : {
                  color: 'success',
                  icon: 'i-lucide-circle-check',
                  title: `${name} finished`,
                  actions: [{ label: 'Show', variant: 'link', onClick: () => void go.push('/downloads/completed') }],
                },
          )
        }
        if (event.type === 'settings') {
          defaultDestination.value = event.settings.defaultDestination ?? null
        }
      },
      load: async () => {
        const [jobs, waiting] = await Promise.all([api.GET('/api/v1/jobs'), api.GET('/api/v1/interactions'), loadSettings()])
        downloads.reset(dataOf(jobs))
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
    /** Gives the server a password, or a new one; this browser stays signed in with it. */
    async setPassword(password: string, currentPassword: string | null = null) {
      await api.PUT('/api/v1/auth/password', { body: { password, currentPassword } })
      await refreshAccess()
    },
  }
})
